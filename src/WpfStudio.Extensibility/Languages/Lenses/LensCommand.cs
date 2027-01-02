namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// A command below the table about a declaration.
/// </summary>
/// <param name="Title">What it says.</param>
/// <param name="Run">What it does.</param>
public sealed record LensCommand(string Title, Action Run);
