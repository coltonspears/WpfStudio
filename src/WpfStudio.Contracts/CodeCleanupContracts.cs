namespace WpfStudio.Contracts;

/// <summary>
/// The steps of a C# code cleanup. <paramref name="ApplyCodeStyle"/> applies only the code-style rules an
/// <c>.editorconfig</c> configures as suggestion, warning or error.
/// </summary>
public sealed record CodeCleanupOptions(bool Format = true, bool SortUsings = false, bool RemoveUnusedUsings = false, bool ApplyCodeStyle = false)
{
    public bool IsEmpty => !Format && !SortUsings && !RemoveUnusedUsings && !ApplyCodeStyle;
}

/// <summary>
/// Cleans one synchronized C# document. With <paramref name="FormatSpans"/>, formatting is limited to those ranges of the
/// current text (the lines changed since the last save); the other steps apply to the whole file.
/// </summary>
public sealed record CodeCleanupRequest(string Path, long Version, CodeCleanupOptions Options, IReadOnlyList<SourceRange>? FormatSpans = null);

/// <summary>Cleans every C# file of one project, or of the solution when <paramref name="ProjectPath"/> is null. Generated files are skipped.</summary>
public sealed record CodeCleanupScopeRequest(string? ProjectPath, CodeCleanupOptions Options);
