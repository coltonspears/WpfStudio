namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// Sent when an extension would say something else above the declarations of a file.
/// </summary>
/// <param name="Path">The file.</param>
public sealed record LensesChangedMessage(string Path);
