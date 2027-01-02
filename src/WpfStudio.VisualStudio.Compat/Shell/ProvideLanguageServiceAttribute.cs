namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Adds a language.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class ProvideLanguageServiceAttribute : RegistrationAttribute
{
    public ProvideLanguageServiceAttribute(object languageService, string languageName, int languageResourceID)
    {
        LanguageService = languageService;
        LanguageName = languageName;
        LanguageResourceID = languageResourceID;
    }

    public object LanguageService { get; }

    public string LanguageName { get; }

    public int LanguageResourceID { get; }

    public bool CodeSense { get; set; }

    public bool EnableCommenting { get; set; }

    public bool MatchBraces { get; set; }

    public bool ShowCompletion { get; set; }

    public bool ShowMatchingBrace { get; set; }

    public bool EnableAsyncCompletion { get; set; }

    public bool EnableLineNumbers { get; set; }

    public bool AutoOutlining { get; set; }

    public bool RequestStockColors { get; set; }

    public int DefaultToInsertSpaces { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
