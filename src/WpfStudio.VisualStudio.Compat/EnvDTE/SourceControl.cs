namespace EnvDTE;

/// <summary>
/// The source control of the solution.
/// </summary>
public interface SourceControl
{
    DTE DTE { get; }

    DTE Parent { get; }

    bool IsItemUnderSCC(string ItemName);

    bool IsItemCheckedOut(string ItemName);

    bool CheckOutItem(string ItemName);
}
