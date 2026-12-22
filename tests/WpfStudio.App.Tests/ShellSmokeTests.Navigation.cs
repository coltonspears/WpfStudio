using System.IO;
using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.CodeCompletion;
using WpfStudio.App.Controls;
using WpfStudio.App.Controls.Editor;
using WpfStudio.App.Features.Workbench;
using WpfStudio.App.ViewModels;

namespace WpfStudio.App.Tests;

public sealed partial class ShellSmokeTests
{
    /// <summary>
    /// Postfix templates, growing selections, the marker bar with next and previous problem, and the file's structure, in the
    /// real editor with a real worker. It leaves the document as it found it.
    /// </summary>
    private static async Task VerifyNavigationAidsAsync(string root, MainWindow window, ShellViewModel shell, EditorSurface editor, EditorViewModel document)
    {
        string shots = Path.Combine(root, "artifacts/screenshots"), original = document.State.Content;
        var bar = Descendants<EditorMarkerBar>(window).Single(item => ReferenceEquals(item.Editor, editor));
        try
        {
            // --- The selection grows along the syntax the worker reads, and back.
            editor.CaretOffset = original.IndexOf("cancellationToken);", StringComparison.Ordinal) + 3;
            var grown = new List<string>();
            for (int i = 0; i < 5; i++)
            {
                await editor.ResizeSelectionAsync(extend: true);
                grown.Add(editor.SelectedText);
            }
            Assert.Equal(["cancellationToken", "200, cancellationToken", "(200, cancellationToken)", "Task.Delay(200, cancellationToken)", "await Task.Delay(200, cancellationToken)"], grown);
            shell.ShrinkSelectionCommand.Execute(null);
            await Idle();
            Assert.Equal("Task.Delay(200, cancellationToken)", editor.SelectedText);

            // --- What is before a dot turns into the loop it is for, in one undo step.
            int line = original.IndexOf("Count++;", StringComparison.Ordinal);
            editor.Document.Insert(line, "Count.\r\n        ");
            editor.CaretOffset = line + "Count".Length;
            editor.Document.Remove(editor.CaretOffset, 1);
            await SettleAsync(document);
            Keyboard.Focus(editor.TextArea);
            editor.TextArea.PerformTextInput(".");
            var popup = await PopupAsync();
            var rows = popup.CompletionList.CompletionData.Select(item => item.Text).ToArray();
            Assert.Contains("CompareTo", rows);
            Assert.True(Array.IndexOf(rows, "for") > Array.IndexOf(rows, "ToString"), "Members come before what the expression can be wrapped in, not: " + string.Join(", ", rows));
            Assert.Single(rows, "for"); // Roslyn has one too.
            editor.TextArea.PerformTextInput("for");
            await Idle();
            Assert.Equal("for", ((ICompletionData)popup.CompletionList.SelectedItem).Text);
            Screenshot((FrameworkElement)popup.Content, Path.Combine(shots, "completion-postfix.png"));
            popup.CompletionList.RequestInsertion(EventArgs.Empty);
            await Idle();
            Assert.Contains("for (int i = 0; i < Count; i++)", document.State.Content);
            Assert.DoesNotContain("Count.for", document.State.Content);
            // The template's name field is active; Escape leaves it as the person would.
            foreach (var open in Application.Current.Windows.OfType<CompletionWindow>().ToArray()) open.Close();

            // --- A template typed out in full matches no member any more, and is still offered.
            document.State.Content = original;
            await Idle();
            editor.Document.Insert(line, "Count.cas\r\n        ");
            editor.CaretOffset = line + "Count.cas".Length;
            await SettleAsync(document);
            Assert.Empty((await document.CompleteAsync(editor.CaretOffset)).Items);
            Keyboard.Focus(editor.TextArea);
            editor.TextArea.PerformTextInput("t");
            popup = await PopupAsync();
            Assert.Equal("cast", ((ICompletionData)popup.CompletionList.SelectedItem).Text);
            popup.Close();

            // --- A problem and the changed lines show on the bar, and the next problem is one command away.
            document.State.Content = original.Replace("Count++; // Set", "Count++; missing(); // Set", StringComparison.Ordinal).Replace("await Task.Delay(200", "await Task.Delay(300", StringComparison.Ordinal);
            await UntilAsync(() => document.Diagnostics.Any(diagnostic => diagnostic.Severity == "Error" && diagnostic.Message.Contains("'missing'", StringComparison.Ordinal)), "the error to be found");
            await UntilAsync(() => document.LineChanges.Count >= 2, "the changed lines");
            int at = document.State.Content.IndexOf("missing", StringComparison.Ordinal);
            editor.CaretOffset = 0;
            shell.NextIssueCommand.Execute(null);
            await Idle();
            Assert.Equal(at, editor.CaretOffset);
            editor.Select(document.State.Content.IndexOf("Count++", StringComparison.Ordinal), "Count".Length);
            await Idle();
            Assert.Contains(editor.Marks(), mark => mark.Kind == EditorMarkKind.Error && mark.Offset == at);
            Assert.Contains(editor.Marks(), mark => mark.Kind == EditorMarkKind.Modified);
            Assert.Equal(3, editor.Marks().Count(mark => mark.Kind == EditorMarkKind.Occurrence));
            Assert.True(bar.ActualWidth > 0 && bar.ActualHeight > 100, "The bar is beside the editor.");
            Screenshot((FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(editor), Path.Combine(shots, "editor-marker-bar.png"));

            // --- The file's structure opens on the member the caret is in.
            editor.Select(0, 0);
            editor.CaretOffset = at;
            shell.ShowFileStructureCommand.Execute(null);
            await UntilAsync(() => shell.Palette.Results.Count > 0, "the file's structure");
            await Idle();
            Assert.Equal(PaletteMode.Outline, shell.Palette.Mode);
            Assert.Equal(["CounterViewModel", "Count", "Increment()", "IncrementLaterAsync(CancellationToken cancellationToken)"], shell.Palette.Results.Select(entry => entry.Label));
            Assert.Equal("Increment()", shell.Palette.Selected?.Label);
            Screenshot((FrameworkElement)window.Content, Path.Combine(shots, "file-structure.png"));
            shell.Palette.NextCommand.Execute(null);
            await shell.Palette.ExecuteCommand.ExecuteAsync(null);
            Assert.Equal(document.State.Content.IndexOf("IncrementLaterAsync", StringComparison.Ordinal), document.State.CaretOffset);
        }
        finally
        {
            shell.Palette.CloseCommand.Execute(null);
            foreach (var open in Application.Current.Windows.OfType<CompletionWindow>().ToArray()) open.Close();
            document.State.Content = original;
            await SettleAsync(document);
        }
    }
}
