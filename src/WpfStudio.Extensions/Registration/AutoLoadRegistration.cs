namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A package that loads by itself once something is true, such as a solution being open.
/// </summary>
/// <param name="Context">The condition's GUID.</param>
/// <param name="Package">The package.</param>
/// <param name="IsSkippedByRules">Whether only older versions, which know no rules, follow this line.</param>
public sealed record AutoLoadRegistration(Guid Context, Guid Package, bool IsSkippedByRules);
