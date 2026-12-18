namespace WpfStudio.Contracts;

/// <summary>
/// Extract to UserControl: the element at the caret of <paramref name="Document"/>, or the one element the selection covers. The
/// plan reads only those; the extraction also reads the chosen <paramref name="Name"/>, <paramref name="Folder"/> (a full path, one
/// of the plan's folders) and whether the resources the element uses are copied with it.
/// </summary>
public sealed record XamlExtractRequest(XamlCompletionRequest Document, int SelectionStart = 0, int SelectionLength = 0,
    string? Name = null, string? Folder = null, bool CopyResources = true);

/// <summary>
/// A folder the new control can go to. <paramref name="Namespace"/> is the namespace that follows from it; <paramref name="TakenTypes"/>
/// are the types that namespace already declares and <paramref name="TakenFiles"/> the file names (without extension) the folder
/// already holds, so a name can be checked as it is typed. <paramref name="Prefix"/> is the XAML prefix the new tag gets, and
/// <paramref name="AddsPrefix"/> says that its xmlns declaration is added to the view's root because none maps that namespace yet.
/// </summary>
public sealed record XamlExtractFolder(string Path, string Label, string Namespace, IReadOnlyList<string> TakenTypes, IReadOnlyList<string> TakenFiles,
    string Prefix = "local", bool AddsPrefix = false);

/// <summary>
/// Something the extraction would break or change. One that <paramref name="Stops"/> it must be fixed first; the others are warnings.
/// <paramref name="Places"/> are where it is, in this view or its code-behind. <paramref name="MessageWithoutCopy"/>, when set, is what
/// the message says instead when the resources are not copied.
/// </summary>
public sealed record XamlExtractProblem(string Message, bool Stops, IReadOnlyList<SourceLocation> Places, string? MessageWithoutCopy = null);

/// <summary>
/// What extracting the element would do, computed before anything is written, or <paramref name="Error"/> saying why it cannot be
/// offered here. <paramref name="Element"/> is the element's tag name and <paramref name="Line"/> its line; the first of
/// <paramref name="Folders"/> is the view's own folder. <paramref name="Resources"/> are the keys of this view's resources the element
/// needs, which the form offers to copy. <paramref name="ProjectFile"/> is the project file's name when the project lists its files and
/// so has the new ones added.
/// </summary>
public sealed record XamlExtractPlan(string? Error, string Element = "", int Line = 0, string SuggestedName = "",
    IReadOnlyList<XamlExtractFolder>? Folders = null, IReadOnlyList<string>? Resources = null, IReadOnlyList<XamlExtractProblem>? Problems = null,
    string? ProjectFile = null);
