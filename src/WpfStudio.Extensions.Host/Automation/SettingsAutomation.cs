using EnvDTE;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// The settings that extensions ask for by category and page.
/// </summary>
internal static class SettingsAutomation
{
    private static readonly string[] TextEditor = ["TabSize", "IndentSize", "InsertTabs", "IndentStyle", "ShowLineNumbers"];

    /// <summary>
    /// The settings of a page.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="category">The category, such as TextEditor.</param>
    /// <param name="page">The page, such as CSharp.</param>
    /// <returns>Its settings.</returns>
    public static Properties Create(IAutomation automation, string category, string page)
    {
        if (!category.Equals("TextEditor", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotImplementedException($"The settings {category}, {page} aren't available in WpfStudio.");
        }

        return PropertiesAutomation.Create(automation, parent: null, TextEditor, name => Read(automation, name));
    }

    private static object? Read(IAutomation automation, string name) => name.ToUpperInvariant() switch
    {
        // The editor takes these from the file's .editorconfig, so the active file says what holds.
        "TABSIZE" or "INDENTSIZE" => (short)(automation.Ide.Documents.Active?.TabSize ?? 4),
        "INSERTTABS"              => false,
        "INDENTSTYLE"             => (short)2,
        "SHOWLINENUMBERS"         => true,
        _                         => null
    };
}
