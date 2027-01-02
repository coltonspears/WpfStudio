namespace WpfStudio.Extensibility.Contributions;

/// <summary>
/// A pane that was added to the IDE.
/// </summary>
/// <param name="Id">What identifies it, also in a saved window layout.</param>
/// <param name="Title">Its title until the content gives another.</param>
/// <param name="Owner">The name of the extension it belongs to.</param>
/// <param name="Side">Where it opens the first time.</param>
/// <param name="Handler">Makes its content.</param>
public sealed record ContributedPane(string Id, string Title, string Owner, PaneSide Side, IPaneHandler Handler);
