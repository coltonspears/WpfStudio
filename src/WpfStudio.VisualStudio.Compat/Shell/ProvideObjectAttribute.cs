namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Registers a class that is made by its id.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public class ProvideObjectAttribute : RegistrationAttribute
{
    public ProvideObjectAttribute(Type objectType)
    {
        ObjectType = objectType;
    }

    public ProvideObjectAttribute(Type objectType, RegistrationMethod registerUsing)
    {
        ObjectType = objectType;
        RegisterUsing = registerUsing;
    }

    public Type ObjectType { get; }

    public RegistrationMethod RegisterUsing { get; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
