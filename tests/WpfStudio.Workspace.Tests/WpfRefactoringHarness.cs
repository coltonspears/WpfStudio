using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Workspace.WpfRefactorings;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Runs the WPF refactorings over a small in-memory project. WPF and CommunityToolkit.Mvvm are not available on Linux, so the
/// few types the refactorings look for are declared here as stand-ins with the same names, namespaces and overloads.
/// </summary>
internal static class WpfRefactoringHarness
{
    public const string Wpf = """
        namespace System.Windows
        {
            public class DependencyObject
            {
                public object GetValue(DependencyProperty dp) => dp;
                public void SetValue(DependencyProperty dp, object? value) { }
                public void SetValue(DependencyPropertyKey key, object? value) { }
            }
            public sealed class DependencyProperty
            {
                public static DependencyProperty Register(string name, Type propertyType, Type ownerType) => new();
                public static DependencyProperty Register(string name, Type propertyType, Type ownerType, PropertyMetadata typeMetadata) => new();
                public static DependencyPropertyKey RegisterReadOnly(string name, Type propertyType, Type ownerType, PropertyMetadata typeMetadata) => new();
                public static DependencyProperty RegisterAttached(string name, Type propertyType, Type ownerType) => new();
                public static DependencyProperty RegisterAttached(string name, Type propertyType, Type ownerType, PropertyMetadata defaultMetadata) => new();
            }
            public sealed class DependencyPropertyKey { public DependencyProperty DependencyProperty => new(); }
            public delegate void PropertyChangedCallback(DependencyObject d, DependencyPropertyChangedEventArgs e);
            public class PropertyMetadata
            {
                public PropertyMetadata() { }
                public PropertyMetadata(object? defaultValue) { }
                public PropertyMetadata(PropertyChangedCallback? propertyChangedCallback) { }
                public PropertyMetadata(object? defaultValue, PropertyChangedCallback? propertyChangedCallback) { }
            }
            public readonly struct DependencyPropertyChangedEventArgs { public object? NewValue => null; }
            public class UIElement : DependencyObject { }
            public class FrameworkElement : UIElement { }
            public enum Visibility { Visible, Hidden, Collapsed }
        }
        namespace System.Windows.Controls
        {
            public class Control : FrameworkElement { }
            public class UserControl : Control { }
        }
        """;

    public const string Toolkit = """
        using System;
        using System.ComponentModel;
        using System.Runtime.CompilerServices;
        namespace CommunityToolkit.Mvvm.ComponentModel
        {
            public abstract class ObservableObject : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;
                protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
                protected bool SetProperty<T>(ref T field, T newValue, [CallerMemberName] string? propertyName = null) { field = newValue; OnPropertyChanged(propertyName); return true; }
            }
            [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)] public sealed class ObservablePropertyAttribute : Attribute { }
            [AttributeUsage(AttributeTargets.Class)] public sealed class ObservableObjectAttribute : Attribute { }
            [AttributeUsage(AttributeTargets.Class)] public sealed class INotifyPropertyChangedAttribute : Attribute { }
        }
        """;

    /// <summary>The WPF refactorings offered at the <c>$$</c> marker of the first source.</summary>
    public static async Task<IReadOnlyList<CodeAction>> ActionsAsync(RoslynFixture fixture)
    {
        var actions = new List<CodeAction>();
        foreach (var provider in WpfRefactoringCatalog.Create())
            await provider.ComputeRefactoringsAsync(new CodeRefactoringContext(fixture.Document, new TextSpan(fixture.Position, 0), actions.Add, CancellationToken.None));
        return actions;
    }

    public static async Task<string[]> TitlesAsync(params string[] sources)
    {
        using var fixture = RoslynFixture.Create([.. sources, Wpf]);
        return [.. (await ActionsAsync(fixture)).Select(action => action.Title)];
    }

    /// <summary>
    /// Applies the action with exactly this title to sources whose line endings are made "\n" first, so that a checkout with
    /// CRLF (raw string literals take the test file's line endings) gives the same result. Compare with <see cref="AssertText"/>.
    /// </summary>
    public static Task<string> ApplyAsync(string title, params string[] sources) =>
        ApplyExactAsync(title, [.. sources.Select(source => source.ReplaceLineEndings("\n"))]);

    public static void AssertText(string expected, string actual) => Assert.Equal(expected.ReplaceLineEndings("\n"), actual);

    /// <summary>Applies the action with exactly this title and returns the changed file, after checking that the project still compiles.</summary>
    public static async Task<string> ApplyExactAsync(string title, params string[] sources)
    {
        using var fixture = RoslynFixture.Create([.. sources, Wpf]);
        var actions = await ActionsAsync(fixture);
        var action = actions.SingleOrDefault(a => a.Title == title)
            ?? throw new Xunit.Sdk.XunitException($"'{title}' was not offered. Offered: {string.Join(" | ", actions.Select(a => a.Title))}");
        var changes = await CodeActionCatalog.GetChangesAsync(action, fixture.Solution, CancellationToken.None);
        Assert.NotNull(changes);
        var after = Assert.Single(changes).After;
        var compilation = await fixture.Document.WithText(after).Project.GetCompilationAsync();
        var errors = compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.ToString()).ToArray();
        Assert.True(errors.Length == 0, "The result does not compile:\n" + string.Join("\n", errors) + "\n" + after);
        return after.ToString();
    }
}
