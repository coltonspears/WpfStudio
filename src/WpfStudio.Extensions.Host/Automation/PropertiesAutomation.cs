using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// The named values of an object.
/// </summary>
internal sealed class PropertiesAutomation : AutomationList<Property>
{
    private readonly IReadOnlyList<string> _names;
    private readonly Func<string, object?> _read;
    private readonly Action<string, object?> _write;

    /// <summary>
    /// Creates the list.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="parent">The object.</param>
    /// <param name="names">The values that are listed.</param>
    /// <param name="read">Reads a value. Null for a name that the object doesn't have.</param>
    /// <param name="write">Changes a value.</param>
    private PropertiesAutomation(IAutomation automation, object? parent, IReadOnlyList<string> names, Func<string, object?> read, Action<string, object?> write)
        : base(automation)
    {
        _names = names;
        _read = read;
        _write = write;
        Parent = parent;
        Interface = PartialObject.Of<Properties>(this);
    }

    public object? Parent { get; }

    public object Application => DTE;

    /// <summary>
    /// The object that extensions get.
    /// </summary>
    public Properties Interface { get; }

    /// <inheritdoc/>
    protected override IReadOnlyList<Property> Items => [.. _names.Where(name => _read(name) is not null).Select(Of)];

    /// <summary>
    /// Creates the list for an object.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="parent">The object.</param>
    /// <param name="names">The values that are listed.</param>
    /// <param name="read">Reads a value. Null for a name that the object doesn't have.</param>
    /// <param name="write">Changes a value. Null when none can be changed.</param>
    /// <returns>The list as extensions see it.</returns>
    public static Properties Create(IAutomation automation, object? parent, IReadOnlyList<string> names, Func<string, object?> read, Action<string, object?>? write = null) =>
        new PropertiesAutomation(automation, parent, names, read, write ?? Refuse).Interface;

    /// <inheritdoc cref="AutomationList{T}.Item"/>
    public new Property Item(object index) => index is string name && _read(name) is not null ? Of(name) : base.Item(index);

    /// <inheritdoc/>
    protected override bool IsNamed(Property item, string name) => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static void Refuse(string name, object? value) => throw new NotSupportedException($"{name} can't be changed from an extension.");

    private Property Of(string name) => PartialObject.Of<Property>(new PropertyAutomation(Automation, Interface, name, () => _read(name), value => _write(name, value)));
}
