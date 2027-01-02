namespace Microsoft.VisualStudio.Extensibility.VSSdkCompatibility;

/// <summary>
/// Gets a part of the editor for a class of an extension.
/// </summary>
/// <typeparam name="TService">The part.</typeparam>
public class MefInjection<TService> : MefInjection<TService, TService>
    where TService : class;
