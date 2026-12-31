using System.IO;
using System.Windows;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Workspace;

namespace WpfStudio.App.Tests;

/// <summary>Cutting code from one editor and pasting it into another, against a real worker.</summary>
public sealed class PastedUsingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-PastedUsings-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public Task CodeCutFromOneFileBringsItsUsingsToAnother() => WpfTest.RunAsync(async () =>
    {
        const string From = "using System.Text;\n\nnamespace Shop;\n\npublic class From\n{\n    StringBuilder _text = new();\n}\n", To = "namespace Shop;\n\npublic class To\n{\n    \n}\n";
        Directory.CreateDirectory(_directory);
        string project = Path.Combine(_directory, "Shop.csproj"), from = Path.Combine(_directory, "From.cs"), to = Path.Combine(_directory, "To.cs");
        await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(from, From);
        await File.WriteAllTextAsync(to, To);
        Assert.Equal(0, (await new BuildService().RunAsync(new(project, BuildOperation.Restore))).ExitCode);
        await using var workspace = new WorkspaceClient();
        await workspace.LoadAsync(new(project));
        using var source = Model(workspace, from, From);
        using var target = Model(workspace, to, To);

        // The analysis of the new text clears the status again, on a slow machine before the test could look.
        var statuses = new List<string>();
        target.PropertyChanged += (_, _) => statuses.Add(target.LanguageStatus);
        var editor = new EditorSurface { ViewModel = source };
        var window = new Window { Content = editor, Width = 600, Height = 300, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        window.Show();
        try
        {
            WpfTest.Settle();
            const string Line = "StringBuilder _text = new();";
            editor.Select(From.IndexOf(Line, StringComparison.Ordinal), Line.Length);
            var cut = new DataObject(DataFormats.UnicodeText, Line);
            // The clipboard belongs to whoever is at this computer, so the events are raised as the editor raises them.
            editor.TextArea.RaiseEvent(new DataObjectCopyingEventArgs(cut, isDragDrop: false));
            editor.SelectedText = "";

            editor.ViewModel = target;
            WpfTest.Settle();
            editor.CaretOffset = To.IndexOf("    \n", StringComparison.Ordinal) + 4;
            editor.TextArea.RaiseEvent(new DataObjectPastingEventArgs(cut, isDragDrop: false, DataFormats.UnicodeText));
            editor.Document.Insert(editor.CaretOffset, Line);

            await EditorTest.UntilAsync(() => editor.Text.StartsWith("using", StringComparison.Ordinal));
            Assert.Equal("using System.Text;\n\n" + To.Replace("    \n", "    " + Line + "\n"), editor.Text);
            Assert.Contains(statuses, status => status.Contains("System.Text", StringComparison.Ordinal));
            // One step back leaves the code without them.
            editor.Undo();
            Assert.Equal(To.Replace("    \n", "    " + Line + "\n"), editor.Text);

            // Several lines are given the indentation of their place first.
            const string Lines = "    StringBuilder _text = new();\n    StringBuilder _more = new();";
            editor.ViewModel = source;
            editor.Text = From.Replace("    StringBuilder _text = new();", Lines, StringComparison.Ordinal);
            WpfTest.Settle();
            editor.Select(editor.Text.IndexOf(Lines, StringComparison.Ordinal), Lines.Length);
            var several = new DataObject(DataFormats.UnicodeText, Lines);
            editor.TextArea.RaiseEvent(new DataObjectCopyingEventArgs(several, isDragDrop: false));
            editor.ViewModel = target;
            editor.Text = To;
            WpfTest.Settle();
            editor.CaretOffset = To.IndexOf("    \n", StringComparison.Ordinal) + 4;
            var paste = new DataObjectPastingEventArgs(several, isDragDrop: false, DataFormats.UnicodeText);
            editor.TextArea.RaiseEvent(paste);
            var indented = Assert.IsType<string>(paste.DataObject.GetData(DataFormats.UnicodeText));
            Assert.NotEqual(Lines, indented);
            editor.Document.Insert(editor.CaretOffset, indented);
            await EditorTest.UntilAsync(() => editor.Text.StartsWith("using", StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    });

    private static EditorViewModel Model(WorkspaceClient workspace, string path, string text) =>
        new(new DocumentState(path, text), workspace, new XamlCompletionService(), new UiDispatcher(Dispatcher.CurrentDispatcher), _ => { }) { Preferences = new(new FontCatalog()) };

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A build server can still hold it.
        }
    }
}
