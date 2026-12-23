using WpfStudio.Contracts;

namespace WpfStudio.Core.Wpf.Usage;

/// <summary>A first script for a control, made from what can be used in it: a start for the user or an agent to put into words.</summary>
public static class UsageDraft
{
    private const int MaximumSteps = 10;

    /// <summary>What to call a view or control in a sentence: "OrderForm" as "Order form".</summary>
    public static string Title(string typeName) => Words(typeName) is { Length: > 0 } words ? char.ToUpperInvariant(words[0]) + words[1..] : typeName;

    public static IReadOnlyList<PreviewDemoStep> Steps(string title, PreviewDemoDescription control)
    {
        var steps = new List<PreviewDemoStep> { new($"{title}.") };
        // What confirms or leaves a form comes last, whatever its place on the page.
        var targets = (control.Targets ?? []).Where(target => target.State != "disabled")
            .OrderBy(target => target.Actions.Contains(PreviewDemoAction.Click) && target.Type == "Button" ? 1 : 0);
        foreach (var target in targets)
        {
            if (steps.Count >= MaximumSteps) break;
            if (Step(target) is { } step) steps.Add(step);
        }
        return steps;
    }

    private static PreviewDemoStep? Step(PreviewDemoTarget target)
    {
        string label = Label(target);
        return target.Actions.Count == 0 ? null : target.Actions[0] switch
        {
            PreviewDemoAction.Type => new($"Type into {label}.", PreviewDemoAction.Type, target.Name, Value: "Sample text"),
            PreviewDemoAction.Select when target.Options is { Count: > 1 } options => new($"Choose {options[1]} in {label}.", PreviewDemoAction.Select, target.Name, Value: options[1]),
            PreviewDemoAction.Set => new($"Move {label} to change its value.", PreviewDemoAction.Set, target.Name, "Value", Middle(target.State)),
            PreviewDemoAction.Expand when target.State != "expanded" => new($"Open {label} to see more.", PreviewDemoAction.Expand, target.Name),
            PreviewDemoAction.Click when target.Type is "CheckBox" or "RadioButton" or "ToggleButton" => new($"Tick {label}.", PreviewDemoAction.Click, target.Name),
            PreviewDemoAction.Click => new($"Press {label}.", PreviewDemoAction.Click, target.Name),
            _ => null
        };
    }

    private static string Label(PreviewDemoTarget target) =>
        target.Type is "TextBox" or "PasswordBox" or "ComboBox" or "Slider" or "ListBox" or "DataGrid" || target.Text is null ? "the " + Words(target.Name) : target.Text;

    /// <summary>"CustomerBox" as "customer box", and "SKUPicker" as "SKU picker".</summary>
    private static string Words(string name)
    {
        var words = new List<string>();
        int start = 0;
        for (int index = 1; index <= name.Length; index++)
        {
            bool ends = index == name.Length || char.IsUpper(name[index]) && (!char.IsUpper(name[index - 1]) || index + 1 < name.Length && char.IsLower(name[index + 1]));
            if (!ends) continue;
            string word = name[start..index];
            words.Add(word.Length > 1 && word.All(char.IsUpper) ? word : word.ToLowerInvariant());
            start = index;
        }
        return string.Join(' ', words);
    }

    /// <summary>A value between the ends of "2 of 0 to 10".</summary>
    private static string Middle(string? state)
    {
        string[] parts = (state ?? "").Split(' ');
        return parts is [_, "of", var low, "to", var high] && double.TryParse(low, System.Globalization.CultureInfo.InvariantCulture, out double from) && double.TryParse(high, System.Globalization.CultureInfo.InvariantCulture, out double to)
            ? (from + (to - from) * 0.6).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) : "1";
    }
}
