namespace WpfStudio.Extensibility.Languages.Regions;

/// <summary>
/// Other parts of a text can be folded now. Sent on the UI thread.
/// </summary>
/// <param name="Path">The file.</param>
public sealed record RegionsChangedMessage(string Path);
