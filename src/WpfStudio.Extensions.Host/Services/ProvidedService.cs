namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// A service that extensions can ask for.
/// </summary>
/// <param name="Names">The types under which they ask for it.</param>
/// <param name="Create">Makes it when it is first needed.</param>
public sealed record ProvidedService(IReadOnlyList<Type> Names, Func<object> Create);
