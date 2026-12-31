namespace WpfStudio.App.Features.Api;

/// <summary>
/// An entry of a combo box: the value it stands for, what it is called, and a line about it.
/// </summary>
public sealed record Choice<T>(T Value, string Label, string Description = "");
