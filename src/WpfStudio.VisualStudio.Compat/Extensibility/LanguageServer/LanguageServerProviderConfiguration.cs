namespace Microsoft.VisualStudio.Extensibility.LanguageServer;

/// <summary>
/// Says for which files a language server is.
/// </summary>
public sealed record LanguageServerProviderConfiguration
{
    public LanguageServerProviderConfiguration(string displayName, DocumentFilter[] appliesTo)
    {
        DisplayName = displayName;
        AppliesTo = appliesTo;
    }

    public string DisplayName { get; }

    public DocumentFilter[] AppliesTo { get; }
}
