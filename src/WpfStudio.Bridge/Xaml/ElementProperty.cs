namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// A property of an element.
/// </summary>
/// <param name="Name">Its name.</param>
/// <param name="Type">The class of its value.</param>
/// <param name="Value">The value as text.</param>
/// <param name="Origin">What set the value, such as a style or the element itself.</param>
/// <param name="BindingPath">The path it is bound to. Null when it isn't bound.</param>
/// <param name="BindingStatus">How its binding does. Null when it isn't bound.</param>
public sealed record ElementProperty(string Name, string Type, string Value, string Origin, string? BindingPath, string? BindingStatus);
