using System.IO;
using WpfStudio.App.Features.XamlAnalysis;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.IO;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Languages;

namespace WpfStudio.App.Features.Extensions.Languages;

/// <summary>
/// The commands that depend on the language, in the files of languages that only extensions know.
/// </summary>
/// <param name="host">The window.</param>
/// <param name="store">The open files.</param>
public sealed class OfferedCodeCommands(IOfferedCodeHost host, DocumentStore store)
{
    /// <summary>
    /// Goes to where the name at the caret is declared.
    /// </summary>
    /// <param name="editor">The file.</param>
    public async Task GoToDefinitionAsync(EditorViewModel editor)
    {
        var caret = editor.State.CaretOffset;
        var found = editor.CodeHelp is { } help ? await help.FindDefinitionsAsync(editor.CaretPlace(), host.Lifetime) : [];
        if (!ReferenceEquals(editor, host.ActiveDocument) || editor.State.CaretOffset != caret)
        {
            return;
        }

        if (found.Count == 0)
        {
            host.ReportStatus("Go to definition works in C# and XAML files, and in languages that an extension knows");

            return;
        }

        await host.ShowDefinitionsAsync([.. found.Select(PlaceOf)]);
    }

    /// <summary>
    /// Lists where the name at the caret is used.
    /// </summary>
    /// <param name="editor">The file.</param>
    public async Task FindReferencesAsync(EditorViewModel editor)
    {
        var found = editor.CodeHelp is { } help ? await help.FindUsesAsync(editor.CaretPlace(), host.Lifetime) : [];
        if (found.Count == 0)
        {
            host.ReportStatus("No references found");

            return;
        }

        var name = NameAtCaret(editor);
        List<NavigationResult> rows = [];
        foreach (var file in found.GroupBy(place => place.Path, StringComparer.OrdinalIgnoreCase))
        {
            var lines = await LinesOfAsync(file.Key);
            rows.AddRange(file.Select(place => RowFor(place, lines.ElementAtOrDefault(place.Line - 1), name)));
        }

        var count = found.Count == 1 ? "1 reference" : $"{found.Count} references";
        host.ShowResults(name is null ? count : $"{count} to {name}", rows);
        host.ReportStatus(count);
    }

    /// <summary>
    /// Renames what stands at the caret, wherever it is used.
    /// </summary>
    /// <param name="editor">The file.</param>
    public async Task RenameAsync(EditorViewModel editor)
    {
        if (editor.CodeHelp is not { } help || NameAtCaret(editor) is not { } currentName)
        {
            return;
        }

        var place = editor.CaretPlace();
        if (await host.AskForNameAsync(editor, currentName) is not { } answer || answer.Name == currentName)
        {
            return;
        }

        if (await help.RenameAsync(place, answer.Name, host.Lifetime) is not { Count: > 0 } changes)
        {
            host.ReportStatus($"No extension knows how to rename {currentName}");

            return;
        }

        var title = $"Rename {currentName} to {answer.Name}";
        if (await host.ReviewAndApplyAsync(title, new WorkspaceEditResult([.. changes.Select(file => EditsOf(file.Path, file.Edits))], [])))
        {
            host.ReportStatus(title);
        }
    }

    /// <summary>
    /// Formats a file or what is selected in it.
    /// </summary>
    /// <param name="editor">The file.</param>
    /// <param name="command">Which of the two.</param>
    public async Task FormatAsync(EditorViewModel editor, CodeCommand command)
    {
        var place = editor.CaretPlace();
        var edits = editor.CodeHelp is { } help
            ? await help.FormatAsync(command == CodeCommand.FormatSelection ? place : new CodePlace(place.Path, place.Offset), host.Lifetime)
            : null;
        if (edits is null)
        {
            host.ReportStatus("Format document is available for C# and XAML, and for languages that an extension knows.");

            return;
        }

        List<DocumentEdits> documents = [];
        if (edits.Count > 0)
        {
            documents.Add(EditsOf(editor.State.Path, edits) with
            {
                Version = editor.State.Version,
                ExpectedTextHash = ProjectXamlAnalysisCoordinator.TextHash(editor.State.Content)
            });
        }

        await host.ApplyFormattingAsync(editor, new WorkspaceEditResult(documents, []), command);
    }

    private static string? NameAtCaret(EditorViewModel editor) => ShellViewModel.IdentifierAt(editor.State.Content, editor.State.CaretOffset);

    // A file that is gone by now still has its row, which then says only where the place was.
    private async Task<IReadOnlyList<string>> LinesOfAsync(string path)
    {
        try
        {
            var text = store.Find(path)?.Content ?? await SharedFile.ReadAllTextAsync(path, host.Lifetime);

            return [.. text.Split('\n').Select(line => line.TrimEnd('\r'))];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static NavigationResult RowFor(CodeLocation place, string? line, string? name)
    {
        var row = new NavigationResult(place.Path, place.Line, place.Column, name ?? "Reference");
        var start = place.Column - 1;

        return string.IsNullOrWhiteSpace(line)
            ? row
            : row.WithLine(line, start, name is not null && string.CompareOrdinal(line, start, name, 0, name.Length) == 0 ? name.Length : 0);
    }

    private static DocumentEdits EditsOf(string path, IReadOnlyList<DocumentEdit> edits) =>
        new(path, 0, [.. edits.Select(edit => new TextEdit(edit.Start, edit.Length, edit.Text))]);

    private static SourceLocation PlaceOf(CodeLocation place) => new(place.Path, 0, 0, place.Line, place.Column);
}
