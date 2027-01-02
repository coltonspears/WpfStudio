namespace WpfStudio.Extensibility.Languages.Lenses;

/// <summary>
/// What a declaration declares.
/// </summary>
public enum CodeElementKind
{
    /// <summary>
    /// Something else, or unknown.
    /// </summary>
    Other,

    /// <summary>
    /// A class or record.
    /// </summary>
    Class,

    /// <summary>
    /// An interface.
    /// </summary>
    Interface,

    /// <summary>
    /// A struct.
    /// </summary>
    Struct,

    /// <summary>
    /// An enum.
    /// </summary>
    Enum,

    /// <summary>
    /// A method.
    /// </summary>
    Method,

    /// <summary>
    /// A constructor.
    /// </summary>
    Constructor,

    /// <summary>
    /// A property.
    /// </summary>
    Property,

    /// <summary>
    /// An event.
    /// </summary>
    Event,

    /// <summary>
    /// A field.
    /// </summary>
    Field
}
