namespace WpfStudio.Extensions.Host.Automation.Texts;

/// <summary>
/// Where a search found something.
/// </summary>
/// <param name="Start">Where it begins.</param>
/// <param name="Length">How long it is.</param>
internal sealed record FoundText(int Start, int Length);
