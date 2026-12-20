namespace WpfStudio.Core.Accessibility;

/// <summary>How loudly one accessibility rule speaks. <see cref="Default"/> is the rule's own choice.</summary>
public enum AccessibilityLevel { Default, Off, Suggestion, Warning }

/// <summary>
/// One check of the XAML accessibility checker. <paramref name="DefaultLevel"/> is what it reports by default; a rule whose
/// <paramref name="DefaultNote"/> is set reports some of its findings louder than others (contrast below 3:1 is a warning).
/// </summary>
public sealed record AccessibilityRule(string Id, string Title, string Description, AccessibilityLevel DefaultLevel, string? DefaultNote = null)
{
    /// <summary>The default as the settings list shows it.</summary>
    public string DefaultText => DefaultNote ?? (DefaultLevel == AccessibilityLevel.Warning ? "Warning" : "Suggestion");
}

/// <summary>Every rule of the checker, in the order the settings and the report list them.</summary>
public static class AccessibilityRules
{
    public const string Prefix = "WSA";

    public const string MissingName = "WSA001", UnlabeledInput = "WSA002", AccessKeyWithoutTarget = "WSA003", UnnamedImage = "WSA004",
        DuplicateAccessKey = "WSA005", MouseOnly = "WSA006", FocusRemoved = "WSA007", FocusVisualRemoved = "WSA008", LowContrast = "WSA009",
        MissingColumnHeader = "WSA010";

    public static IReadOnlyList<AccessibilityRule> All { get; } =
    [
        new(MissingName, "Control without an accessible name", "A button, check box, menu item, tab or link whose content is an image, an icon or nothing: a screen reader announces only its type.", AccessibilityLevel.Suggestion),
        new(UnlabeledInput, "Input without a label", "A text box, combo box, slider, date picker, list or progress bar that no label names: a screen reader cannot say what to enter.", AccessibilityLevel.Suggestion),
        new(AccessKeyWithoutTarget, "Access key with nowhere to go", "A Label with an underlined access key and no Target: pressing Alt and the key does nothing.", AccessibilityLevel.Suggestion),
        new(UnnamedImage, "Image without a name", "An image outside a named control: a screen reader announces it as \"image\". Name it, or mark it as decoration.", AccessibilityLevel.Suggestion),
        new(DuplicateAccessKey, "Duplicate access key", "Two controls of one menu or one window share an access key: Alt and the key moves between them instead of acting.", AccessibilityLevel.Warning),
        new(MouseOnly, "Only a mouse can use it", "A mouse handler or MouseBinding on an element that cannot take keyboard focus: keyboard and screen reader users cannot reach it.", AccessibilityLevel.Warning),
        new(FocusRemoved, "Keyboard focus removed", "Focusable or IsTabStop set to False on a control people operate: Tab skips it.", AccessibilityLevel.Suggestion),
        new(FocusVisualRemoved, "Keyboard focus hidden", "FocusVisualStyle removed where no template trigger shows keyboard focus instead: keyboard users cannot see where they are.", AccessibilityLevel.Suggestion),
        new(LowContrast, "Text contrast too low", "Text whose colour and background are known and below WCAG's 4.5:1 (3:1 for large text).", AccessibilityLevel.Warning, "Warning below 3:1, otherwise suggestion"),
        new(MissingColumnHeader, "Column without a header", "A GridView or DataGrid column with no Header: a screen reader cannot say what the column holds.", AccessibilityLevel.Suggestion),
    ];

    public static AccessibilityRule? Find(string id) => All.FirstOrDefault(rule => rule.Id == id);

    public static bool IsAccessibilityDiagnostic(string id) => id.Length == 6 && id.StartsWith(Prefix, StringComparison.Ordinal) && char.IsAsciiDigit(id[3]);
}
