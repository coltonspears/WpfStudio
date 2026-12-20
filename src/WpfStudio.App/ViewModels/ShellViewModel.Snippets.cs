using System.IO;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// Snippets of your own and Surround with. Your snippets are read in the background once a document is open, and again when
/// their folders or the workspace change; Surround with lists its wrappers in the command palette.
/// </summary>
public sealed partial class ShellViewModel
{
    private const string SurroundQuery = "> Surround with: ";
    private UserSnippetLibrary? _snippets;
    private XamlSurround? _xamlSurround;

    /// <summary>The XAML containers the Wrap refactoring offered for one editor's selection, at one version of its text.</summary>
    private sealed record XamlSurround(EditorViewModel Editor, XamlRefactoringRequest Request, IReadOnlyList<string> Containers);

    public UserSnippetLibrary Snippets => _snippets ??= CreateSnippetLibrary();

    private UserSnippetLibrary CreateSnippetLibrary()
    {
        var library = new UserSnippetLibrary(_paths.DataDirectory, () => Workspace is null ? null : WorkspaceRoot, _dispatcher, AppendOutput);
        Messenger.Register<UserSnippetLibrary, WorkspaceChangedMessage>(library, static (snippets, _) => snippets.WorkspaceChanged());
        _lifetime.Token.Register(library.Dispose);
        return library;
    }

    /// <summary>Nothing is read at start-up; the first open document starts the read, before anyone can type a shortcut.</summary>
    private void InitializeSnippets() =>
        Documents.CollectionChanged += (_, _) =>
        {
            if (Documents.Count > 0 && !Snippets.IsStarted) Snippets.EnsureStarted();
        };

    /// <summary>Reads your snippets again from the repository's <c>.wpfstudio/snippets</c> and your own snippets folder.</summary>
    [RelayCommand]
    private Task ReloadSnippetsAsync() => GuardAsync(async () =>
    {
        if (await Snippets.ReloadAsync(reportAll: true) is not { } load) return;
        var skipped = load.Problems.Count > 0 ? $"; {load.Problems.Count} skipped, see Output" : "";
        Status = load.Snippets.Count == 0 && load.Problems.Count == 0
            ? $"No snippets of your own yet. Put .snippet or .json files in {Snippets.RepositoryFolder ?? Snippets.PersonalFolder}"
            : $"Snippets reloaded: {load.Snippets.Count} of your own from {load.Files} {(load.Files == 1 ? "file" : "files")}{skipped}";
    });

    /// <summary>Shows your personal snippets folder, making it first if needed.</summary>
    [RelayCommand]
    private Task OpenSnippetsFolderAsync() => GuardAsync(() =>
    {
        Directory.CreateDirectory(Snippets.PersonalFolder);
        _desktop.Reveal(Snippets.PersonalFolder);
        Snippets.EnsureStarted();
        return Task.CompletedTask;
    });

    /// <summary>
    /// Opens the command palette on the wrappers for the selection: statements, regions and your SurroundsWith snippets in C#, and
    /// for whole XAML elements the containers the XAML Wrap refactoring offers there.
    /// </summary>
    [RelayCommand]
    private Task SurroundWithAsync() => GuardAsync(async () =>
    {
        _xamlSurround = null;
        if (ActiveDocument is not { IsReadOnly: false } editor || !(editor.IsCSharp || editor.IsXaml))
        {
            Status = "Surround with works in C# and XAML editors";
            return;
        }
        Snippets.EnsureStarted();
        if (editor.IsXaml)
        {
            IReadOnlyList<string> containers = [];
            if (_workspace.IsConnected)
            {
                var request = editor.SurroundRequest();
                var offers = await _workspace.GetXamlRefactoringsAsync(request, _lifetime.Token);
                // The answer is for the text it was asked about; a later edit or another document makes it stale.
                if (!ReferenceEquals(ActiveDocument, editor) || !XamlRefactoringSourceCurrent(editor, request)) return;
                if (offers.FirstOrDefault(offer => offer.Kind == XamlRefactoringKinds.Wrap)?.Form?.Choices is { } choices)
                    containers = SnippetSurround.XamlContainers.Where(choices.Contains).ToArray();
                if (containers.Count > 0) _xamlSurround = new(editor, request, containers);
            }
            if (containers.Count == 0 && !SnippetCatalog.SurroundsFor(".xaml").Any())
            {
                Status = _workspace.IsConnected
                    ? "Select whole XAML elements to surround them. The root element, property elements and resources cannot be wrapped."
                    : "Surround with for XAML needs the language service, which starts when a solution or project is open.";
                return;
            }
        }
        Palette.OpenCommands(SurroundQuery);
    });

    /// <summary>The palette's Surround with entries for the active editor, your own snippets first.</summary>
    private IEnumerable<PaletteEntry> SurroundEntries()
    {
        if (ActiveDocument is not { IsReadOnly: false } editor) yield break;
        if (editor.IsCSharp)
        {
            foreach (var template in SnippetCatalog.SurroundsFor(".cs").Concat(SnippetSurround.CSharp)) yield return SurroundEntry(editor, template);
            yield break;
        }
        if (!editor.IsXaml) yield break;
        if (_xamlSurround is { } xaml && ReferenceEquals(xaml.Editor, editor) && xaml.Request.Document.Version == editor.State.Version)
            foreach (var container in xaml.Containers)
                yield return new PaletteEntry("Surround with: " + container, "Wraps the selected elements; where they sit in their parent moves to the " + container,
                    () => WrapXamlAsync(xaml, container), "Snippets", Icon: "Markup");
        foreach (var snippet in SnippetCatalog.SurroundsFor(".xaml")) yield return SurroundEntry(editor, snippet);
    }

    private PaletteEntry SurroundEntry(EditorViewModel editor, CodeSnippet template) =>
        new("Surround with: " + template.Title, template.OriginLabel.Length > 0 ? SnippetDetail(template) : "Wraps the selected lines; Tab moves between the fields",
            () =>
            {
                Surround(editor, template);
                return Task.CompletedTask;
            }, "Snippets", Icon: "Braces");

    /// <summary>What the palette says under a snippet: its shortcut, whether it wraps the selection, and where a snippet of your own came from.</summary>
    private static string SnippetDetail(CodeSnippet snippet) => string.Join(" · ", new[]
    {
        snippet.Shortcut.Length > 0 && snippet.IsExpansion ? snippet.Shortcut + " ⇥" : "",
        snippet.WrapsSelection ? "wraps the selection" : "",
        snippet.OriginLabel.Length > 0 ? snippet.OriginLabel + ": " + snippet.File : ""
    }.Where(part => part.Length > 0));

    /// <summary>With nothing selected, the caret's line is surrounded.</summary>
    private void Surround(EditorViewModel editor, CodeSnippet template)
    {
        if (!Documents.Contains(editor) || editor.IsReadOnly) return;
        ActiveDocument = editor;
        if (editor.SelectionLength == 0)
        {
            var text = editor.State.Content;
            var caret = Math.Clamp(editor.State.CaretOffset, 0, text.Length);
            int start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1, end = text.IndexOf('\n', caret);
            if (end < 0) end = text.Length;
            if (end > start && text[end - 1] == '\r') end--;
            if (string.IsNullOrWhiteSpace(text[start..end]))
            {
                Status = "Select the lines to surround";
                return;
            }
            editor.RestoreSelection(end, start, end - start);
        }
        editor.InsertSnippet(template);
    }

    /// <summary>Applies the XAML Wrap refactoring in the editor as one undoable change; an edit that reaches other files goes to the change review.</summary>
    private Task WrapXamlAsync(XamlSurround surround, string container) => GuardAsync(async () =>
    {
        var editor = surround.Editor;
        const string stale = "The XAML changed. Choose Surround with again.";
        if (!XamlRefactoringSourceCurrent(editor, surround.Request))
        {
            Status = stale;
            return;
        }
        var request = surround.Request with { Kind = XamlRefactoringKinds.Wrap, Choices = new XamlRefactoringChoices(Container: container) };
        var result = await _workspace.ApplyXamlRefactoringAsync(request, _lifetime.Token);
        if (result.Error is { } error)
        {
            Status = error;
            return;
        }
        if (!XamlRefactoringSourceCurrent(editor, surround.Request))
        {
            Status = stale;
            return;
        }
        var title = "Wrap in " + container;
        if (result.Edit is not { Documents: [var only] } edit || !Path.GetFullPath(only.Path).Equals(editor.State.Path, StringComparison.OrdinalIgnoreCase)
            || editor.ApplyReplacements?.Invoke(only.Edits.Select(change => new TextReplacement(change.Start, change.Length, change.NewText)).ToArray()) != true)
        {
            await ReviewXamlRefactoringAsync(editor, surround.Request, title, result);
            return;
        }
        ActiveDocument = editor;
        Status = edit.Warnings.Count > 0 ? title + ": " + string.Join(" ", edit.Warnings) : "Wrapped in " + container;
    });
}
