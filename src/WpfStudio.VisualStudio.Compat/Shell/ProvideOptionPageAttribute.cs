namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Adds a page of settings.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public class ProvideOptionPageAttribute : RegistrationAttribute
{
    public ProvideOptionPageAttribute(Type pageType, string categoryName, string pageName, short categoryResourceID, short pageNameResourceID, bool supportsAutomation)
    {
        PageType = pageType;
        CategoryName = categoryName;
        PageName = pageName;
        CategoryResourceID = categoryResourceID;
        PageNameResourceID = pageNameResourceID;
        SupportsAutomation = supportsAutomation;
    }

    public ProvideOptionPageAttribute(Type pageType, string categoryName, string pageName, short categoryResourceID, short pageNameResourceID, bool supportsAutomation, int sort)
    {
        PageType = pageType;
        CategoryName = categoryName;
        PageName = pageName;
        CategoryResourceID = categoryResourceID;
        PageNameResourceID = pageNameResourceID;
        SupportsAutomation = supportsAutomation;
        Sort = sort;
    }

    public ProvideOptionPageAttribute(Type pageType, string categoryName, string pageName, short categoryResourceID, short pageNameResourceID, bool supportsAutomation, string[] keywords)
    {
        PageType = pageType;
        CategoryName = categoryName;
        PageName = pageName;
        CategoryResourceID = categoryResourceID;
        PageNameResourceID = pageNameResourceID;
        SupportsAutomation = supportsAutomation;
        Keywords = keywords;
    }

    public ProvideOptionPageAttribute(Type pageType, string categoryName, string pageName, short categoryResourceID, short pageNameResourceID, bool supportsAutomation, string keywordListResourceName)
    {
        PageType = pageType;
        CategoryName = categoryName;
        PageName = pageName;
        CategoryResourceID = categoryResourceID;
        PageNameResourceID = pageNameResourceID;
        SupportsAutomation = supportsAutomation;
        KeywordListResourceName = keywordListResourceName;
    }

    public Type PageType { get; }

    public string CategoryName { get; }

    public string PageName { get; }

    public short CategoryResourceID { get; }

    public short PageNameResourceID { get; }

    public bool SupportsAutomation { get; }

    public int Sort { get; }

    public string[] Keywords { get; }

    public string KeywordListResourceName { get; }

    public bool SupportsProfiles { get; set; }

    public bool NoShowAllView { get; set; }

    public bool IsInUnifiedSettings { get; set; }

    public bool ProvidesLocalizedCategoryName { get; set; }

    public override void Register(RegistrationContext context)
    {
    }

    public override void Unregister(RegistrationContext context)
    {
    }
}
