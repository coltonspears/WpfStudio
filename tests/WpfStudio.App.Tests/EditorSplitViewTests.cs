using System.Windows;
using System.Windows.Data;
using WpfStudio.App.Controls;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Tests;

/// <summary>Two views of one file in a tab, as the document template puts them together.</summary>
public sealed class EditorSplitViewTests
{
    private static readonly string Code = "class Sample\n{\n" + string.Concat(Enumerable.Range(1, 200).Select(line => $"    int _field{line};\n")) + "}\n";

    [Fact]
    public Task BothViewsShowOneTextAndTheOneUsedLastAnswers() => InSplitAsync((split, model) =>
    {
        model.SecondView = SecondView.Below;
        WpfTest.Settle();
        var (first, second) = (split.Editor!, split.Second!);
        Assert.Same(first.Document, second.Document);
        Assert.Equal((3, 0), (split.RowDefinitions.Count, split.ColumnDefinitions.Count));
        Assert.True(first.Leads);

        // A place asked for goes to the view that was used last, and leaves the other where it is.
        second.TakeLead();
        int place = Code.IndexOf("_field150", StringComparison.Ordinal);
        model.Navigate(place);
        WpfTest.Settle();
        Assert.Equal((0, place), (first.CaretOffset, second.CaretOffset));
        Assert.True(second.VerticalOffset > 0);
        Assert.Equal(0, first.VerticalOffset);

        // An edit in one is there in the other, in the file, and undone from either.
        second.Document.Insert(place, "x");
        Assert.Equal(first.Text, model.State.Content);
        Assert.Contains("x_field150", first.Text);
        first.TakeLead();
        first.Undo();
        Assert.Equal(Code, model.State.Content);

        // The caret of the view that is not used is not the file's.
        first.CaretOffset = 5;
        second.CaretOffset = 40;
        Assert.Equal(5, model.State.CaretOffset);
    });

    [Fact]
    public Task TheViewUsedLastIsTheOneThatStays() => InSplitAsync((split, model) =>
    {
        model.SecondView = SecondView.Below;
        WpfTest.Settle();
        split.Second!.TakeLead();
        model.Navigate(Code.IndexOf("_field120", StringComparison.Ordinal));
        WpfTest.Settle();
        var (caret, top) = (split.Second!.CaretOffset, split.Second.VerticalOffset);

        // The same second view moves beside the first.
        var second = split.Second;
        model.SecondView = SecondView.Beside;
        WpfTest.Settle();
        Assert.Same(second, split.Second);
        Assert.Equal((0, 3), (split.RowDefinitions.Count, split.ColumnDefinitions.Count));

        model.SecondView = SecondView.None;
        WpfTest.Settle();
        Assert.Null(split.Second);
        Assert.Single(split.Children);
        Assert.True(split.Editor!.Leads);
        Assert.Same(split.Editor, split.ActiveEditor);
        Assert.Equal((caret, caret), (split.Editor.CaretOffset, model.State.CaretOffset));
        Assert.Equal(top, split.Editor.VerticalOffset);
        split.Editor.Document.Insert(0, "// ");
        Assert.StartsWith("// class", model.State.Content);
    });

    private static Task InSplitAsync(Action<EditorSplitView, EditorViewModel> verify) => WpfTest.RunAsync(() => EditorTest.InEditorAsync("Sample.cs", Code, editor =>
    {
        var window = Window.GetWindow(editor);
        window.Content = null;
        WpfTest.Settle();
        var split = new EditorSplitView { First = editor, Editor = editor };
        split.SetBinding(EditorSplitView.SecondViewProperty, new Binding(nameof(EditorViewModel.SecondView)) { Source = editor.ViewModel });
        window.Content = split;
        WpfTest.Settle();
        verify(split, editor.ViewModel!);
        return Task.CompletedTask;
    }));
}
