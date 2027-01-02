namespace WpfStudio.Extensions.Menus;

/// <summary>
/// A menu table that isn't laid out as expected.
/// </summary>
/// <param name="message">What is wrong with it.</param>
public sealed class InvalidCommandTableException(string message) : Exception(message);
