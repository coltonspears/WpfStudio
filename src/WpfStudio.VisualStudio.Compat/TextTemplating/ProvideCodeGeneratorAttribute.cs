using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.TextTemplating.VSHost;

/// <summary>
/// Registers a generator with the package.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideCodeGeneratorAttribute : RegistrationAttribute
{
    public ProvideCodeGeneratorAttribute(Type type, string name, string description, bool generatesDesignTimeSource)
    {
        Type = type;
        Name = name;
        Description = description;
        GeneratesDesignTimeSource = generatesDesignTimeSource;
    }

    public Type Type { get; }

    public string Name { get; }

    public string Description { get; }

    public bool GeneratesDesignTimeSource { get; }

    public string ProjectSystem { get; set; }

    public bool RegisterCodeBase { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
