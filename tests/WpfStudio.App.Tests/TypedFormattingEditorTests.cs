using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

/// <summary>Formatting as code is typed, against a real worker.</summary>
public sealed class TypedFormattingEditorTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-TypedFormatting-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public Task AStatementIsFormattedWhileTypingGoesOn() => WpfTest.RunAsync(async () =>
    {
        const string code = "class A\r\n{\r\n    void Run()\r\n    {\r\n        int a=1\r\n    }\r\n}\r\n";
        Directory.CreateDirectory(_directory);
        string project = Path.Combine(_directory, "App.csproj"), file = Path.Combine(_directory, "A.cs");
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(file, code);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await using var workspace = new WorkspaceClient();
        await workspace.LoadAsync(new(project));
        using var model = new EditorViewModel(new DocumentState(file, code), workspace, new XamlCompletionService(), new UiDispatcher(Dispatcher.CurrentDispatcher), _ => { })
        {
            Preferences = new(new FontCatalog())
        };
        var editor = new EditorSurface
        {
            ViewModel = model
        };
        var window = new Window
        {
            Content = editor,
            Width = 600,
            Height = 300,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false
        };
        window.Show();
        try
        {
            WpfTest.Settle();
            editor.CaretOffset = code.IndexOf("a=1", StringComparison.Ordinal) + 3;
            Type(editor, ";");
            // The next letters come before the answer does.
            Type(editor, "b");

            await EditorTest.UntilAsync(() => editor.Text.Contains("int a = 1;b", StringComparison.Ordinal));
            Assert.Equal(editor.Text.IndexOf(";b", StringComparison.Ordinal) + 2, editor.CaretOffset);
            editor.Undo();
            Assert.Contains("int a=1;b", editor.Text, StringComparison.Ordinal);

            // Turned off, it stays as it is typed.
            model.Preferences!.FormatWhileTyping = false;
            Type(editor, "=2;");
            await Task.Delay(500);
            Assert.Contains("int a=1;b=2;", editor.Text, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });

    private static void Type(EditorSurface editor, string text)
    {
        foreach (var letter in text)
            editor.TextArea.PerformTextInput(new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, editor.TextArea, letter.ToString())));
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException)
        {
            // A handle that closes late leaves a folder in the temporary directory.
        }
    }
}
