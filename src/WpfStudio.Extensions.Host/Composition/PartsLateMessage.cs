namespace WpfStudio.Extensions.Host.Composition;

/// <summary>
/// An extension has come too late for its parts to be used. They are used from the next start on.
/// </summary>
/// <param name="Extension">The extension's name.</param>
public sealed record PartsLateMessage(string Extension);
