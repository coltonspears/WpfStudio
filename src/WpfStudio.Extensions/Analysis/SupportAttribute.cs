namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// Marks a type or member of a stand-in for Visual Studio that doesn't do everything the original does. The compatibility
/// report reads the mark, so what a user is told comes from the code itself.
/// </summary>
/// <param name="support">How well it is supported.</param>
/// <param name="note">What is missing, in words for the user.</param>
[AttributeUsage(AttributeTargets.All)]
public sealed class SupportAttribute(ApiSupport support, string note = "") : Attribute
{
    /// <summary>
    /// How well it is supported.
    /// </summary>
    public ApiSupport Support { get; } = support;

    /// <summary>
    /// What is missing, in words for the user.
    /// </summary>
    public string Note { get; } = note;
}
