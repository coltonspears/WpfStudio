using System.Globalization;
using System.Text;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Core.UiTestRecord;

/// <summary>What a recorded step says in the list, in a generated test's comments and to agents: "Click button 'Save'".</summary>
public static class UiTestRecordDescriptions
{
    /// <summary>Quoted values longer than this are cut with an ellipsis.</summary>
    public const int MaximumQuoted = 60;

    public static string Describe(UiTestRecordStep step)
    {
        string target = Target(step.Target, step.ElementType);
        return step.Kind switch
        {
            UiTestRecordKinds.Click => $"Click {target}",
            UiTestRecordKinds.Type => $"Type {Quote(step.Value ?? "")} into {Label(step.Target, step.ElementType)}",
            UiTestRecordKinds.Secret => $"Type the password from {(string.IsNullOrEmpty(step.Variable) ? "an environment variable" : step.Variable)} into {Label(step.Target, step.ElementType)}",
            UiTestRecordKinds.Select => $"Select {(step.Value is { Length: > 0 } item ? Quote(item) : "item " + ((step.Index ?? 0) + 1).ToString(CultureInfo.InvariantCulture))} in {Label(step.Target, step.ElementType)}",
            UiTestRecordKinds.Toggle => step.Value switch
            {
                "true" => $"Check {Label(step.Target, step.ElementType)}",
                "false" => $"Uncheck {Label(step.Target, step.ElementType)}",
                _ => $"Set {Label(step.Target, step.ElementType)} to neither checked nor unchecked",
            },
            UiTestRecordKinds.Key => $"Press {step.Value}" + (step.Target.Kind == UiTestRecordLocatorKinds.None ? "" : " in " + Label(step.Target, step.ElementType)),
            UiTestRecordKinds.WindowOpened => $"Window {WindowLabel(step.Window)} opens",
            UiTestRecordKinds.WindowClosed => $"Window {WindowLabel(step.Window)} closes",
            UiTestRecordKinds.Check => step.Check switch
            {
                UiTestRecordChecks.TextEquals => $"Check that the text of {Label(step.Target, step.ElementType)} is {Quote(step.Value ?? "")}",
                UiTestRecordChecks.IsEnabled => $"Check that {Label(step.Target, step.ElementType)} is {(step.Value == "false" ? "disabled" : "enabled")}",
                UiTestRecordChecks.IsVisible => $"Check that {Label(step.Target, step.ElementType)} is {(step.Value == "false" ? "hidden" : "visible")}",
                UiTestRecordChecks.IsChecked => $"Check that {Label(step.Target, step.ElementType)} is {(step.Value == "false" ? "unchecked" : "checked")}",
                UiTestRecordChecks.ItemCount => $"Check that {Label(step.Target, step.ElementType)} has {step.Value} items",
                _ => $"Check {Label(step.Target, step.ElementType)}",
            },
            _ => $"{step.Kind} {target}",
        };
    }

    /// <summary>"button 'Save'": the control type in words, then what finds the element.</summary>
    public static string Target(UiTestRecordLocator locator, string? elementType = null)
    {
        string type = TypeWords(locator.ControlType, elementType);
        return locator.Kind switch
        {
            UiTestRecordLocatorKinds.Path or UiTestRecordLocatorKinds.None => $"{Article(type)} {type}",
            _ => $"{type} {Quote(locator.Value ?? "")}",
        };
    }

    /// <summary>"'NameBox'", or "a text box" when nothing names the element.</summary>
    public static string Label(UiTestRecordLocator locator, string? elementType = null) => locator.Kind switch
    {
        UiTestRecordLocatorKinds.Path or UiTestRecordLocatorKinds.None => Target(locator, elementType),
        _ => Quote(locator.Value ?? ""),
    };

    /// <summary>How the step finds its element, for the badge's tooltip and for agents: "AutomationId NameBox".</summary>
    public static string Locator(UiTestRecordLocator locator) => locator.Kind switch
    {
        UiTestRecordLocatorKinds.AutomationId => $"AutomationId {locator.Value}",
        UiTestRecordLocatorKinds.Name => $"x:Name {locator.Value}, which WPF reports as the AutomationId",
        UiTestRecordLocatorKinds.AutomationName => $"AutomationProperties.Name {Quote(locator.Value ?? "")} of {Article(locator.ControlType ?? "element")} {locator.ControlType ?? "element"}",
        UiTestRecordLocatorKinds.Text => $"the text {Quote(locator.Value ?? "")} of {Article(locator.ControlType ?? "element")} {locator.ControlType ?? "element"}",
        UiTestRecordLocatorKinds.Path => "the position " + string.Join(" > ", (locator.Path ?? []).Select(part =>
            part.ControlType + " " + (part.Index + 1).ToString(CultureInfo.InvariantCulture))) + " in its window",
        _ => "nothing: it cannot be found again",
    } + (locator.Note is { Length: > 0 } note ? ". " + note : "");

    public static string WindowLabel(UiTestRecordWindow? window) =>
        window?.Title is { Length: > 0 } title ? Quote(title) : window?.AutomationId is { Length: > 0 } id ? Quote(id) : "(untitled)";

    /// <summary>Text between single quotes, on one line and cut to <see cref="MaximumQuoted"/> characters.</summary>
    public static string Quote(string text)
    {
        var builder = new StringBuilder(Math.Min(text.Length, MaximumQuoted) + 3);
        builder.Append('\'');
        foreach (char c in text)
        {
            if (builder.Length > MaximumQuoted)
            {
                builder.Append('…');
                break;
            }
            builder.Append(char.IsControl(c) || c is '\u2028' or '\u2029' or '\u0085' ? ' ' : c);
        }
        return builder.Append('\'').ToString();
    }

    private static string Article(string words) => words.Length > 0 && "aeiou".Contains(char.ToLowerInvariant(words[0])) ? "an" : "a";

    /// <summary>A UI Automation control type in words: Edit is "text box", ListItem "list item".</summary>
    public static string TypeWords(string? controlType, string? elementType = null) => controlType switch
    {
        "Edit" => elementType?.EndsWith("PasswordBox", StringComparison.Ordinal) == true ? "password box" : "text box",
        "ComboBox" => "combo box",
        "CheckBox" => "check box",
        "RadioButton" => "radio button",
        "ListItem" => "list item",
        "List" => "list",
        "TabItem" => "tab",
        "Tab" => "tab control",
        "DataGrid" => "data grid",
        "DataItem" => "row",
        "MenuItem" => "menu item",
        "TreeItem" => "tree item",
        "Hyperlink" => "link",
        "Text" => "text",
        "Window" => "window",
        "Custom" or "Pane" or "Group" or null or "" => SimpleType(elementType) is { Length: > 0 } simple ? simple : "element",
        _ => Words(controlType),
    };

    private static string SimpleType(string? elementType)
    {
        if (string.IsNullOrEmpty(elementType)) return "";
        return elementType[(Math.Max(elementType.LastIndexOf('.'), elementType.LastIndexOf('+')) + 1)..];
    }

    /// <summary>ToggleButton is "toggle button".</summary>
    private static string Words(string pascal)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < pascal.Length; i++)
        {
            if (i > 0 && char.IsUpper(pascal[i]) && !char.IsUpper(pascal[i - 1])) builder.Append(' ');
            builder.Append(char.ToLowerInvariant(pascal[i]));
        }
        return builder.ToString();
    }
}
