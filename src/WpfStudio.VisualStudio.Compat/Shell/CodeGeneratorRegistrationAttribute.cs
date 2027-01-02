namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Registers a generator for the projects of a language.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class CodeGeneratorRegistrationAttribute : RegistrationAttribute
{
    public CodeGeneratorRegistrationAttribute(Type generatorType, string generatorName, string contextGuid)
    {
        ArgumentNullException.ThrowIfNull(generatorType);

        GeneratorType = generatorType;
        GeneratorName = generatorName;
        ContextGuid = contextGuid;
        GeneratorRegKeyName = generatorType.Name;
        GeneratorGuid = generatorType.GUID;
    }

    public Type GeneratorType { get; }

    public string GeneratorName { get; }

    public string ContextGuid { get; }

    public Guid GeneratorGuid { get; }

    public string GeneratorRegKeyName { get; set; }

    public bool GeneratesDesignTimeSource { get; set; }

    public bool GeneratesSharedDesignTimeSource { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
