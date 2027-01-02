using Microsoft.VisualStudio.Extensibility.Commands;

namespace WpfStudio.Extensions.Host.NewModel.Commands;

/// <summary>
/// Writes the shortcuts of extensions as WpfStudio's keymap does.
/// </summary>
internal static class ModelShortcuts
{
    private const string VirtualKey = "VK_";

    private static readonly Dictionary<string, string> s_names = new()
    {
        ["Backspace"] = "Back",
        ["BACK"] = "Back",
        ["Break"] = "Cancel",
        ["CANCEL"] = "Cancel",
        ["CapsLock"] = "Capital",
        ["CAPITAL"] = "Capital",
        ["Enter"] = "Return",
        ["RETURN"] = "Return",
        ["Period"] = "OemPeriod",
        ["OEM_PERIOD"] = "OemPeriod",
        ["OEM_COMMA"] = "OemComma",
        ["OEM_PLUS"] = "OemPlus",
        ["OEM_MINUS"] = "OemMinus",
        ["OEM_1"] = "OemSemicolon",
        ["OEM_2"] = "OemQuestion",
        ["OEM_3"] = "OemTilde",
        ["OEM_4"] = "OemOpenBrackets",
        ["OEM_5"] = "OemPipe",
        ["OEM_6"] = "OemCloseBrackets",
        ["OEM_7"] = "OemQuotes",
        ["PrintScreen"] = "Snapshot",
        ["SNAPSHOT"] = "Snapshot",
        ["ScrollLock"] = "Scroll",
        ["SCROLL"] = "Scroll",
        ["PRIOR"] = "PageUp",
        ["NEXT"] = "PageDown"
    };

    /// <summary>
    /// Writes a shortcut.
    /// </summary>
    /// <param name="shortcut">The shortcut.</param>
    /// <returns>The text, or null when it has no key.</returns>
    public static string? Of(CommandShortcutConfiguration shortcut)
    {
        if (StrokeOf(shortcut.Mod1, shortcut.Key1) is not { } first)
        {
            return null;
        }

        return shortcut.Key2 is { } key && StrokeOf(shortcut.Mod2 ?? ModifierKey.None, key) is { } second ? $"{first}, {second}" : first;
    }

    private static string? StrokeOf(ModifierKey modifiers, Key key)
    {
        var name = NameOf(key.ToString());
        if (name.Length == 0)
        {
            return null;
        }

        var control = (modifiers & ModifierKey.Control) != 0 ? "Ctrl+" : "";
        var alt = (modifiers & ModifierKey.LeftAlt) != 0 ? "Alt+" : "";
        var shift = (modifiers & (ModifierKey.ControlShift ^ ModifierKey.Control)) != 0 ? "Shift+" : "";

        return control + alt + shift + name;
    }

    private static string NameOf(string key)
    {
        var name = key.StartsWith(VirtualKey, StringComparison.Ordinal) ? key[VirtualKey.Length..] : key;

        return name switch
        {
            "" or "None"                                     => "",
            _ when s_names.TryGetValue(name, out var own)    => own,
            [>= '0' and <= '9']                              => $"D{name}",
            ['N', 'U', 'M', 'P', 'A', 'D', var digit]        => $"NumPad{digit}",
            _ when name.Length > 1 && name.All(char.IsUpper) => name[0] + name[1..].ToLowerInvariant(),
            _                                                => name
        };
    }
}
