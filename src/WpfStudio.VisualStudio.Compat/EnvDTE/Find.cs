namespace EnvDTE;

/// <summary>
/// Searches text.
/// </summary>
public interface Find
{
    DTE DTE { get; }

    DTE Parent { get; }

    string FindWhat { get; set; }

    string ReplaceWith { get; set; }

    bool MatchCase { get; set; }

    bool MatchWholeWord { get; set; }

    bool Backwards { get; set; }
}
