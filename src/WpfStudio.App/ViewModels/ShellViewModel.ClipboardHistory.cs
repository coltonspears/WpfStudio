using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.ClipboardHistory;
using WpfStudio.Core.Text.ClipboardHistory;
using WpfStudio.Core.Text.PasteAs;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The clipboard history (Edit › Paste from history…, Ctrl+Shift+V) and Edit › Paste as. Copies made in the editors are
/// seen by <see cref="ClipboardHistoryCapture"/>; the history lives in memory only and goes when WpfStudio closes.
/// </summary>
public sealed partial class ShellViewModel : IClipboardHistoryHost
{
    // Registering the copy handler is the only work done at startup, and it costs nothing until a copy happens.
    private readonly ClipboardHistoryStore _clipboardHistory = ClipboardHistoryCapture.Start();
    private ClipboardHistoryViewModel? _clipboardHistoryPicker;

    /// <summary>The picker overlay. Made on first use; its view is built the first time it opens.</summary>
    public ClipboardHistoryViewModel ClipboardHistory => _clipboardHistoryPicker ??= new(this, _clipboardHistory, _clipboard);

    /// <summary>Keeps a copy or cut made in an editor. A copy too large to keep stays on the clipboard only.</summary>
    internal void RecordEditorCopy(ClipboardHistoryEntry entry) => _clipboardHistory.Add(entry);

    /// <summary>The entries kept, newest first, for tests and the picker.</summary>
    internal IReadOnlyList<ClipboardHistoryEntry> ClipboardHistoryEntries => _clipboardHistory.Entries;

    /// <summary>Edit › Paste from history…: the picker over the active editor, or a word in the status bar when none can take a paste.</summary>
    [RelayCommand] private void PasteFromHistory() => ClipboardHistory.Open();

    /// <summary>
    /// Edit › Paste as: the clipboard's text converted as <paramref name="kind"/> names (a <see cref="PasteAsKind"/>),
    /// inserted at the caret or over the selection as one undo step. Refuses, saying why, when the file or the
    /// clipboard does not suit the conversion.
    /// </summary>
    [RelayCommand]
    private Task PasteAsAsync(string? kind) => GuardAsync(async () =>
    {
        if (!Enum.TryParse<PasteAsKind>(kind, out var conversion)) return;
        if (await PasteAsIntoAsync(conversion) is { } refusal) Status = refusal;
    });

    /// <summary>Pastes the clipboard's text converted; null when it was pasted, else why not.</summary>
    internal async Task<string?> PasteAsIntoAsync(PasteAsKind kind)
    {
        if (((IClipboardHistoryHost)this).PasteTarget is not { } editor) return "Open a file you can edit to paste into it";
        var language = PasteAsConversion.LanguageOf(editor.State.Path);
        if (!PasteAsConversion.IsOffered(kind, language)) return PasteAsConversion.NotOfferedMessage(kind);
        if (_clipboard.TryGetText() is not { Length: > 0 } text) return "The clipboard holds no text. Copy something and try again.";
        (string? Code, IReadOnlyList<string> Usings, string? Refusal) classes = (null, [], null);
        if (kind is PasteAsKind.JsonClasses or PasteAsKind.XmlClasses)
        {
            // Inferring types from a large sample takes a while: off the UI thread, and the paste only lands where it was asked for.
            var version = editor.State.Version;
            var place = (editor.SelectionStart, editor.SelectionLength, editor.State.CaretOffset);
            classes = await Task.Run(() => kind == PasteAsKind.JsonClasses ? PasteAsJsonClasses.Generate(text) : PasteAsXmlClasses.Generate(text));
            if (classes.Code is null) return classes.Refusal;
            if (!ReferenceEquals(ActiveDocument, editor) || editor.State.Version != version) return "The file changed while the classes were generated. Paste them again.";
            if ((editor.SelectionStart, editor.SelectionLength, editor.State.CaretOffset) != place) return "The caret moved while the classes were generated. Paste them again.";
        }
        var document = editor.State.Content;
        var newline = PasteAsInsertion.NewLine(document);
        var start = editor.SelectionLength > 0 ? editor.SelectionStart : editor.State.CaretOffset;
        var indentation = PasteAsInsertion.Indentation(document, start);
        Core.Text.TextReplacement? usings = null;
        string inserted;
        switch (kind)
        {
            case PasteAsKind.JsonClasses or PasteAsKind.XmlClasses:
                inserted = PasteAsInsertion.IndentFollowingLines(classes.Code!, indentation, newline);
                usings = PasteAsInsertion.Usings(document, classes.Usings);
                break;
            case PasteAsKind.Path:
                var outcome = PasteAsPath.Convert(text, language, editor.State.Path, Projects, Workspace?.Path);
                if (outcome.Text is null) return outcome.Refusal;
                inserted = outcome.Text;
                break;
            default:
                inserted = PasteAsConversion.Convert(kind, text, language, indentation, newline);
                break;
        }
        var plan = PasteAsInsertion.Plain(document, editor.SelectionStart, editor.SelectionLength, editor.State.CaretOffset, inserted);
        if (usings is { } top) plan = PasteAsInsertion.With(plan, top);
        ClipboardHistoryPaste.Apply(editor, plan);
        Status = kind switch
        {
            PasteAsKind.JsonClasses or PasteAsKind.XmlClasses =>
                $"Pasted C# classes for the {(kind == PasteAsKind.JsonClasses ? "JSON" : "XML")}" + (usings is null ? "" : ", and the usings they need"),
            PasteAsKind.Path => "Pasted the path",
            PasteAsKind.Comment => "Pasted as comments",
            _ => "Pasted as " + PasteAsConversion.Label(kind),
        };
        return null;
    }

    /// <summary>The command palette's entries for the history and each Paste as conversion, in the Edit group.</summary>
    private IEnumerable<PaletteEntry> ClipboardHistoryCommands()
    {
        yield return Command("Edit", "Paste from history…", PasteFromHistoryCommand, shortcut: "Ctrl+Shift+V", icon: "Copy", detail: "One of the last 30 copies made in the editors");
        yield return Command("Edit", "Paste as C# string literal", PasteAsCommand, nameof(PasteAsKind.CSharpString), detail: "Quotes, backslashes and line breaks escaped");
        yield return Command("Edit", "Paste as C# verbatim string", PasteAsCommand, nameof(PasteAsKind.VerbatimString), detail: "An @\"…\" string with quotes doubled");
        yield return Command("Edit", "Paste as C# raw string", PasteAsCommand, nameof(PasteAsKind.RawString), detail: "A \"\"\"…\"\"\" string indented to the caret's line");
        yield return Command("Edit", "Paste JSON as C# classes", PasteAsCommand, nameof(PasteAsKind.JsonClasses), icon: "Braces", detail: "Classes for the JSON sample on the clipboard");
        yield return Command("Edit", "Paste XML as C# classes", PasteAsCommand, nameof(PasteAsKind.XmlClasses), icon: "Braces", detail: "Classes with which XmlSerializer reads the XML sample on the clipboard");
        yield return Command("Edit", "Paste as XML-escaped text", PasteAsCommand, nameof(PasteAsKind.XmlEscaped), icon: "Markup", detail: "For XAML attribute values and element content");
        yield return Command("Edit", "Paste as comment", PasteAsCommand, nameof(PasteAsKind.Comment), detail: "Line comments in C#, one comment block in XAML and XML");
        yield return Command("Edit", "Paste path as a C# string or a pack URI", PasteAsCommand, nameof(PasteAsKind.Path), icon: "Link", detail: "A file path of the solution, as C# or XAML names it");
    }

    EditorViewModel? IClipboardHistoryHost.PasteTarget => ActiveDocument is { IsReadOnly: false } document ? document : null;
    void IClipboardHistoryHost.ReportStatus(string status) => Status = status;
    void IClipboardHistoryHost.ClipboardHistoryOpenChanged()
    {
        // The designer's native preview draws above WPF content, so it hides while the picker is open.
        if (ClipboardHistory.IsOpen) Designer.IsOverlayOpen = true;
        else UpdateDesignerOverlay();
    }
}
