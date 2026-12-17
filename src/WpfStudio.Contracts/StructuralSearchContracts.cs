namespace WpfStudio.Contracts;

/// <summary>What a <c>$name$</c> placeholder of a structural search pattern stands for.</summary>
public enum StructuralSearchPlaceholderKind
{
    /// <summary>Any expression; parentheses around it do not matter.</summary>
    Expression,
    /// <summary>A single name, such as a variable, a method name or a parameter name.</summary>
    Identifier,
    /// <summary>Any type, such as <c>int</c> or <c>List&lt;string&gt;</c>.</summary>
    Type,
    /// <summary>A run of zero or more arguments, or of parameters in a parameter list.</summary>
    Arguments,
    /// <summary>A run of zero or more statements in a block.</summary>
    Statements
}

/// <summary>Whether what a placeholder binds must be a literal such as <c>42</c> or <c>"text"</c>.</summary>
public enum StructuralSearchLiteral { Any, LiteralOnly, NotLiteral }

/// <summary>
/// A placeholder as the user set it up. <paramref name="TextPattern"/> is a regular expression the bound text must match;
/// <paramref name="TypeName"/> a type an expression's type must be or derive from, written in full
/// (<c>System.Threading.Tasks.Task</c>) or as a C# keyword.
/// </summary>
public sealed record StructuralSearchPlaceholder(string Name, StructuralSearchPlaceholderKind Kind, string? TextPattern = null, string? TypeName = null,
    StructuralSearchLiteral Literal = StructuralSearchLiteral.Any);

/// <summary>
/// A structural search. With <paramref name="Path"/> only that file is searched; with <paramref name="ProjectPath"/> only that
/// project's files; with neither, every loaded project. <paramref name="Placeholders"/> overrides what each placeholder stands for and
/// constrains it; those not listed take the kind read from where they stand. <paramref name="AnalyzeOnly"/> reads the pattern and
/// the replacement and resolves type names without searching. At most <paramref name="Limit"/> matches are returned; all are counted.
/// </summary>
public sealed record StructuralSearchRequest(long Generation, string Pattern, string? Replacement = null,
    IReadOnlyList<StructuralSearchPlaceholder>? Placeholders = null, string? Path = null, string? ProjectPath = null, int Limit = 2000,
    bool AnalyzeOnly = false);

/// <summary>
/// A placeholder as the pattern reads it: the kinds possible where it stands, the kind in use, whether it is in the replacement,
/// and, for a type constraint, whether the type name resolves in the loaded projects.
/// </summary>
public sealed record StructuralSearchPlaceholderInfo(string Name, IReadOnlyList<StructuralSearchPlaceholderKind> Possible,
    StructuralSearchPlaceholderKind Kind, bool InReplacement = false, string? TypeStatus = null, bool TypeResolved = false);

/// <summary>
/// How the pattern was read. <paramref name="ReadAs"/> is "an expression", "statements", "a member declaration" or "a catch clause";
/// when it could not be read, <paramref name="PatternError"/> says why and where. <paramref name="ReplacementError"/> refuses a
/// replacement that would not parse, before any search.
/// </summary>
public sealed record StructuralSearchAnalysis(string? ReadAs, string? PatternError, string? ReplacementError,
    IReadOnlyList<StructuralSearchPlaceholderInfo> Placeholders)
{
    public bool CanSearch => ReadAs is not null && PatternError is null;
}

/// <summary>What one placeholder bound to in a match, as the source writes it.</summary>
public sealed record StructuralSearchBinding(string Name, string Text);

/// <summary>
/// One match. <paramref name="Key"/> tells it apart from the file's other matches across edits elsewhere in the file;
/// <paramref name="FileHash"/> is the hash of the text it was found in. Line and column are one-based; <paramref name="Text"/> is
/// the matched code, shortened to one line.
/// </summary>
public sealed record StructuralSearchMatch(string Path, int Start, int Length, int Line, int Column, string Text,
    IReadOnlyList<StructuralSearchBinding> Bindings, string Key, string FileHash, string? ProjectName = null);

/// <summary>
/// A structural search's answer. <paramref name="Total"/> counts every match, <paramref name="Matches"/> holds at most the
/// request's limit (<paramref name="Truncated"/> then says so). <paramref name="FilesSkipped"/> are files the text prefilter showed
/// cannot match, so they were never parsed. <paramref name="Status"/> says why nothing was searched, when nothing was.
/// </summary>
public sealed record StructuralSearchResult(long Generation, StructuralSearchAnalysis Analysis, IReadOnlyList<StructuralSearchMatch> Matches,
    int Total, bool Truncated, int FilesSearched, int FilesSkipped, string? Status = null)
{
    public static StructuralSearchResult Unavailable(long generation, string status) =>
        new(generation, new(null, status, null, []), [], 0, false, 0, 0, status);
}

/// <summary>
/// The matches of one file a replace is asked for. <paramref name="FileHash"/> is the hash of the text the search saw;
/// <paramref name="Keys"/> are the chosen matches' keys, or null for every match in the file.
/// </summary>
public sealed record StructuralSearchTarget(string Path, string FileHash, IReadOnlyList<string>? Keys = null);

/// <summary>
/// Computes, but does not apply, the replacement of <paramref name="Search"/>'s matches. With <paramref name="Targets"/> null every
/// match in the search's scope is replaced; otherwise only the matches named there. Every file is searched again first.
/// </summary>
public sealed record StructuralSearchReplaceRequest(StructuralSearchRequest Search, IReadOnlyList<StructuralSearchTarget>? Targets = null);

/// <summary>
/// The edits of a structural replace for the change review, or <paramref name="Error"/> saying why there are none.
/// <paramref name="Nested"/> counts matches left out because an outer match that contains them is replaced; <paramref name="Failed"/>
/// counts matches whose rewrite would not parse; <paramref name="Changed"/> counts targeted files that changed since the search;
/// <paramref name="Missing"/> counts chosen matches that are no longer there.
/// </summary>
public sealed record StructuralSearchReplaceResult(WorkspaceEditResult? Edit, int Replaced, int Nested = 0, int Failed = 0, int Changed = 0,
    int Missing = 0, string? Error = null);
