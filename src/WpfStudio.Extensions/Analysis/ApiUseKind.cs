namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// What part of an API is used.
/// </summary>
public enum ApiUseKind
{
    /// <summary>
    /// A type by itself.
    /// </summary>
    Type,

    /// <summary>
    /// A method or constructor, with the types of its parameters.
    /// </summary>
    Method,

    /// <summary>
    /// A field.
    /// </summary>
    Field,

    /// <summary>
    /// A property or field known only by name, because an attribute or XAML names it.
    /// </summary>
    Name
}
