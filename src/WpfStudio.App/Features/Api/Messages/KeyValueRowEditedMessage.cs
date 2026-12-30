namespace WpfStudio.App.Features.Api;

/// <summary>
/// A row of a table was edited. Every table on the same messenger hears it, so it says which row.
/// </summary>
public sealed record KeyValueRowEditedMessage(KeyValueRowViewModel Row);
