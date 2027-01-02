namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Gives files with an ending to a language.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideLanguageExtensionAttribute : RegistrationAttribute
{
    public ProvideLanguageExtensionAttribute(object languageService, string extension)
    {
        LanguageService = languageService;
        Extension = extension;
    }

    public object LanguageService { get; }

    public string Extension { get; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
