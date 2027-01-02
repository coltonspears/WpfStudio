using System.Reflection.Metadata.Ecma335;

namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// What one of Visual Studio's assemblies has to be filled up with for an extension.
/// </summary>
internal sealed class FillerPlan
{
    /// <summary>
    /// Creates a plan without any types.
    /// </summary>
    public FillerPlan()
    {
        Metadata = new MetadataBuilder();
        Signatures = new SignatureCopier(Metadata);
    }

    /// <summary>
    /// The assembly that is made.
    /// </summary>
    public MetadataBuilder Metadata { get; }

    /// <summary>
    /// Writes signatures for it.
    /// </summary>
    public SignatureCopier Signatures { get; }

    /// <summary>
    /// The types to fill in that aren't nested in another, by their full names.
    /// </summary>
    public Dictionary<string, FillerType> Types { get; } = [];
}
