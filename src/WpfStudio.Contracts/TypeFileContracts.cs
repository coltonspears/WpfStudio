namespace WpfStudio.Contracts;

/// <summary>Where a type-file refactoring is asked for: a synchronized C# document and the caret in it.</summary>
public sealed record TypeFileRequest(string Path, int Position, long Version);

/// <summary>
/// What the type-file refactorings can do at the caret. <paramref name="MoveTitle"/> is set when the type at the caret can move to a
/// file of its own (for example "Move Customer to Customer.cs"), and <paramref name="MoveProblem"/> says why not when it cannot.
/// <paramref name="RenameTitle"/> and <paramref name="RenameProblem"/> do the same for renaming the file after its type.
/// </summary>
public sealed record TypeFileOffer(long Version, string? MoveTitle = null, string? MoveProblem = null, string? RenameTitle = null, string? RenameProblem = null)
{
    public bool CanMove => MoveTitle is not null;
    public bool CanRename => RenameTitle is not null;
}

/// <summary>
/// A computed type-file refactoring for the change review. <paramref name="Edit"/> holds the text edits, new files included;
/// <paramref name="RenameFrom"/> and <paramref name="RenameTo"/> name a file that is renamed on disk once the review is accepted.
/// <paramref name="Error"/> says why there is nothing to review. <paramref name="Summary"/> is one line for the status bar.
/// </summary>
public sealed record TypeFileEditResult(WorkspaceEditResult? Edit, string? Error = null, string? RenameFrom = null, string? RenameTo = null, string? Summary = null)
{
    public bool IsRename => RenameFrom is not null && RenameTo is not null;
}

/// <summary>Which files "Sync namespaces with folders" looks at.</summary>
public enum TypeFileScope { CurrentFile, CurrentFolder, CurrentProject, Solution }

/// <summary>
/// Asks for every C# file in <paramref name="Scope"/> to declare the namespace its folder implies. <paramref name="Path"/> is the
/// current file (for the file and folder scopes), <paramref name="ProjectPath"/> the current project. With
/// <paramref name="UpdateXaml"/> the XAML that names the moved types (xmlns and x:Class) changes too. <paramref name="XamlOverlays"/>
/// are the open XAML buffers, which take the place of their files.
/// </summary>
public sealed record TypeFileSyncRequest(TypeFileScope Scope, string? Path, string? ProjectPath, bool UpdateXaml = true,
    IReadOnlyList<XamlDocumentOverlay>? XamlOverlays = null);

/// <summary>What a language worker without the type-file refactorings answers.</summary>
public static class TypeFileMessages
{
    public const string Unsupported = "This language worker cannot move types between files. Reload the workspace to restart the language service, then try again.";
}
