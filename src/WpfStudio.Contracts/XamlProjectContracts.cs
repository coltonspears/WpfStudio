namespace WpfStudio.Contracts;

public sealed record XamlDocumentOverlay(string Path, string Text, long Version);
public sealed record XamlProjectAnalysisRequest(long Generation, IReadOnlyList<XamlDocumentOverlay> Overlays,
    string? ProjectPath = null, int MaximumFiles = 512, int MaximumFileCharacters = 1_000_000,
    int MaximumTotalCharacters = 8_000_000, int MaximumDiagnostics = 2000);
public sealed record XamlFileAnalysisResult(string Path, string ProjectPath, string ProjectName, long? Version,
    string? TextHash, string State, IReadOnlyList<WorkspaceDiagnostic> Diagnostics, string? Status = null);
public sealed record XamlProjectAnalysisResult(long Generation, long SemanticRevision, bool Accepted,
    IReadOnlyList<XamlFileAnalysisResult> Files, int TotalFiles, bool Truncated = false, string? Status = null);
/// <summary>An on-demand search for XAML nobody uses and StaticResource uses that fail at run time. <paramref name="ProjectPath"/>
/// limits which files findings are reported in; usages are always looked for across the whole solution.</summary>
public sealed record XamlCleanupRequest(long Generation, IReadOnlyList<XamlDocumentOverlay> Overlays, string? ProjectPath = null, int MaximumFindings = 5000);
/// <summary>
/// One cleanup finding. <paramref name="Kind"/> is one of <see cref="XamlCleanupKinds"/>; <paramref name="Confidence"/> is
/// "Certain" or "Likely", and <paramref name="Reason"/> says why. <paramref name="Subject"/> is the key, name or alias the finding is
/// about. A removable finding carries the span to delete in the text that was analysed, whose hash is <paramref name="TextHash"/>.
/// </summary>
public sealed record XamlCleanupFinding(string Kind, string Confidence, string Subject, string Path, string? ProjectName, int Line, int Column,
    int Start, int Length, string Reason, string? Fix = null, string? TextHash = null, int RemoveStart = -1, int RemoveLength = 0,
    string? RelatedPath = null, int RelatedLine = 0, bool Identical = false);
/// <summary>What a cleanup analysis found and what it looked at. <paramref name="Limits"/> names inputs it could not see.</summary>
public sealed record XamlCleanupResult(long Generation, bool Accepted, IReadOnlyList<XamlCleanupFinding> Findings, int XamlFiles, int Projects,
    long ElapsedMilliseconds, bool Truncated = false, IReadOnlyList<string>? Limits = null, string? Status = null);
/// <summary>The kinds of <see cref="XamlCleanupFinding"/>, in the order a report shows them.</summary>
public static class XamlCleanupKinds
{
    public const string WillFail = "WillFail";
    public const string UnusedResource = "UnusedResource";
    public const string UnmergedDictionary = "UnmergedDictionary";
    public const string DuplicateKey = "DuplicateKey";
    public const string UnusedName = "UnusedName";
    public const string UnusedNamespace = "UnusedNamespace";
    public static IReadOnlyList<string> All { get; } = [WillFail, UnusedResource, UnmergedDictionary, DuplicateKey, UnusedName, UnusedNamespace];
}
public sealed record RefreshDiskDocumentsRequest(IReadOnlyList<string>? Paths = null, int MaximumFiles = 2048);
public sealed record RefreshDiskDocumentsResult(bool Accepted, bool Changed, int RefreshedFiles,
    bool Truncated = false, string? Status = null, int PendingFiles = 0);
