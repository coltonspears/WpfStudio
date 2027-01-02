namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// A button of a message box.
/// </summary>
/// <param name="Text">Its text.</param>
/// <param name="Result">The number that Windows gives for it.</param>
internal sealed record MessageBoxButton(string Text, int Result);
