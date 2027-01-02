using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.TextTemplating.VSHost;

/// <summary>
/// Gives new files with an ending a generator.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideCodeGeneratorExtensionAttribute : RegistrationAttribute
{
    public ProvideCodeGeneratorExtensionAttribute(string name, string extension)
    {
        Name = name;
        Extension = extension;
    }

    public string Name { get; }

    public string Extension { get; }

    public string ProjectSystem { get; set; }

    public string ProjectSystemPackage { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
