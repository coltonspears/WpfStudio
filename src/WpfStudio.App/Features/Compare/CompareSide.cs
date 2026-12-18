using WpfStudio.Core.Documents;

namespace WpfStudio.App.Features.Compare;

/// <summary>Where one side of a comparison comes from.</summary>
public enum CompareSideKind
{
    /// <summary>A file as it is on disk, followed when it changes there.</summary>
    File,
    /// <summary>An open editor's text, unsaved edits included, followed as it is edited.</summary>
    Editor,
    /// <summary>The clipboard's text when the comparison was made; it does not change afterwards.</summary>
    Clipboard,
    /// <summary>An open document's file on disk, shown as what the editor last saved.</summary>
    SavedVersion
}

/// <summary>One side of a comparison. Immutable: choosing another side, or swapping, makes a new one.</summary>
public sealed record CompareSide(CompareSideKind Kind, string? Path = null, DocumentState? Document = null, string? Text = null)
{
    public const string ClipboardName = "Clipboard";
    public const string SavedVersionName = "Saved version on disk";

    public static CompareSide File(string path) => new(CompareSideKind.File, System.IO.Path.GetFullPath(path));
    public static CompareSide Editor(DocumentState document) => new(CompareSideKind.Editor, document.Path, document);
    public static CompareSide Clipboard(string text) => new(CompareSideKind.Clipboard, Text: text);
    public static CompareSide SavedVersion(string path) => new(CompareSideKind.SavedVersion, System.IO.Path.GetFullPath(path));

    /// <summary>True when the side is read from disk, so a change there should refresh the comparison.</summary>
    public bool IsOnDisk => Kind is CompareSideKind.File or CompareSideKind.SavedVersion;

    /// <summary>The name in the title: the file's name, "Clipboard", or the file's name marked as saved.</summary>
    public string ShortName => Kind switch
    {
        CompareSideKind.Clipboard => ClipboardName,
        CompareSideKind.SavedVersion => System.IO.Path.GetFileName(Path) + " (saved)",
        _ => System.IO.Path.GetFileName(Path) ?? ""
    };

    /// <summary>What the side is, above its column: the full path, "Clipboard", or "Saved version on disk".</summary>
    public string Name => Kind switch
    {
        CompareSideKind.Clipboard => ClipboardName,
        CompareSideKind.SavedVersion => SavedVersionName,
        CompareSideKind.Editor when Document is { IsDirty: true } => Path + " (unsaved edits)",
        _ => Path ?? ""
    };

    /// <summary>The folder a file picker for the other side starts in.</summary>
    public string? Folder => Path is null ? null : System.IO.Path.GetDirectoryName(Path);

    public bool IsSameFile(string path) => Path is not null && string.Equals(Path, System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
}

/// <summary>An entry of a side's "Change" menu: an open tab, or browsing for any file.</summary>
public sealed record CompareChoice(string Label, string Detail, Func<Task> Choose, string IconKind = "");

/// <summary>What a comparison needs from the shell.</summary>
public interface ICompareHost
{
    /// <summary>The open editors, in tab order, offered first when choosing a side.</summary>
    IReadOnlyList<DocumentState> OpenDocuments { get; }
    /// <summary>The file picker, starting in <paramref name="folder"/>; null when cancelled.</summary>
    Task<string?> PickFileAsync(string title, string? folder);
    Task<bool> ConfirmAsync(string title, string message);
    /// <summary>For work nobody awaits; safe on any thread.</summary>
    void ReportFault(Exception fault);
}
