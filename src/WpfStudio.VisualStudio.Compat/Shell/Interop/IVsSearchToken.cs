namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// One word of what is searched for.
/// </summary>
public interface IVsSearchToken
{
    string OriginalTokenText { get; }

    uint TokenStartPosition { get; }

    string ParsedTokenText { get; }

    uint ParseError { get; }
}
