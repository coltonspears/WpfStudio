namespace WpfStudio.Extensions.Host.Composition;

/// <summary>
/// A part that can't be used, because it needs something that isn't there.
/// </summary>
/// <param name="Part">The part.</param>
/// <param name="Needed">What it needs.</param>
/// <param name="Found">How many there are of it. More than one is as bad as none.</param>
internal sealed record PartFault(string Part, string Needed, int Found);
