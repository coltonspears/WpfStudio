namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Marks a type of an assembly from outside, as <see cref="SupportAttribute"/> does on the type itself. It is for types whose
/// source is somebody else's and stays as it is.
/// </summary>
/// <param name="type">The type.</param>
/// <param name="support">How well it is supported.</param>
/// <param name="note">What is missing, in words for the user.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class TypeSupportAttribute(Type type, ApiSupport support, string note) : Attribute
{
    /// <summary>
    /// The type.
    /// </summary>
    public Type Type { get; } = type;

    /// <summary>
    /// How well it is supported.
    /// </summary>
    public ApiSupport Support { get; } = support;

    /// <summary>
    /// What is missing, in words for the user.
    /// </summary>
    public string Note { get; } = note;
}
