namespace WpfStudio.App.Features.Api;

/// <summary>
/// A row of this table was edited, added or removed.
/// </summary>
public sealed record KeyValueTableEditedMessage(KeyValueTableViewModel Table);
