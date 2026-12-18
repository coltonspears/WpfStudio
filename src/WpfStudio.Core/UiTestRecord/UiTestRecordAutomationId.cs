using System.Text;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.UiTestRecord;

/// <summary>
/// Writes <c>AutomationProperties.AutomationId</c> on an element in its XAML, so a recorded test finds the element by its id rather than
/// by its text or its place among its siblings. The edit goes through the same checks as every other XAML property edit.
/// </summary>
public static class UiTestRecordAutomationId
{
    public const string Property = "AutomationProperties.AutomationId";
    public const int MaximumLength = 128;

    /// <summary>Why the text cannot be an AutomationId the recorder writes; null when it can.</summary>
    public static string? Problem(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return "Enter an AutomationId.";
        if (id.Length > MaximumLength) return $"An AutomationId can have at most {MaximumLength} characters.";
        if (!char.IsAsciiLetter(id[0]) && id[0] != '_') return "Start the AutomationId with a letter.";
        if (id.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))) return "Use only letters, digits, '_', '-' and '.' in the AutomationId.";
        return null;
    }

    /// <summary>
    /// The edit that adds the id to the element whose start tag is at <paramref name="element"/>. An element written inside a template
    /// is refused: every element made from the template would get the same id.
    /// </summary>
    /// <param name="sourceAssembly">The assembly the XAML is compiled into.</param>
    public static XamlPropertyEditResult Create(string path, string text, long version, SourceLocation element, string? sourceAssembly, string id)
    {
        if (Problem(id) is { } problem) return new(null, problem, problem);
        var edit = XamlPropertyEditService.CreateEdit(new(path, text, version, element, version, DocumentStore.Hash(Encoding.UTF8.GetBytes(text)), Property, id,
            OwnerType: "System.Windows.Automation.AutomationProperties", OwnerAssembly: "PresentationCore", IsAttached: true, SourceAssembly: sourceAssembly));
        if (edit.AffectsTemplate)
        {
            const string template = "This element is written inside a template, so every element made from it would get the same AutomationId. "
                + "Give the id where the template is used, or bind it to something that differs per item.";
            return new(null, template, template);
        }
        return edit;
    }
}
