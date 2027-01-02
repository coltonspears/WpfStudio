namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Describes a state by a rule.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideUIContextRuleAttribute : RegistrationAttribute
{
    public ProvideUIContextRuleAttribute(string contextGuid, string name, string expression, string[] termNames, string[] termValues, uint delay = 0)
    {
        ContextGuid = contextGuid;
        Name = name;
        Expression = expression;
        TermNames = termNames;
        TermValues = termValues;
        Delay = delay;
    }

    public string ContextGuid { get; }

    public string Name { get; }

    public string Expression { get; }

    public string[] TermNames { get; }

    public string[] TermValues { get; }

    public uint Delay { get; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
