namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// What is known about the support of one thing.
/// </summary>
/// <param name="Support">How well it is supported.</param>
/// <param name="Note">What is missing, in words for the user. Empty when there is nothing to say.</param>
public sealed record SupportAnswer(ApiSupport Support, string Note)
{
    /// <summary>
    /// The answer for what simply works.
    /// </summary>
    public static SupportAnswer Works { get; } = new(ApiSupport.Works, "");
}
