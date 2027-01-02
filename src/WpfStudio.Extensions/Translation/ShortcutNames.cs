using WpfStudio.Extensions.Menus;

namespace WpfStudio.Extensions.Translation;

/// <summary>
/// Writes the keys of a command table the way the keymap reads them.
/// </summary>
public static class ShortcutNames
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [0x08] = "Back",
        [0x09] = "Tab",
        [0x0D] = "Return",
        [0x1B] = "Escape",
        [0x20] = "Space",
        [0x21] = "PageUp",
        [0x22] = "PageDown",
        [0x23] = "End",
        [0x24] = "Home",
        [0x25] = "Left",
        [0x26] = "Up",
        [0x27] = "Right",
        [0x28] = "Down",
        [0x2D] = "Insert",
        [0x2E] = "Delete",
        [0x6A] = "Multiply",
        [0x6B] = "Add",
        [0x6D] = "Subtract",
        [0x6E] = "Decimal",
        [0x6F] = "Divide",
        [0xBA] = "OemSemicolon",
        [0xBB] = "OemPlus",
        [0xBC] = "OemComma",
        [0xBD] = "OemMinus",
        [0xBE] = "OemPeriod",
        [0xBF] = "OemQuestion",
        [0xC0] = "OemTilde",
        [0xDB] = "OemOpenBrackets",
        [0xDC] = "OemPipe",
        [0xDD] = "OemCloseBrackets",
        [0xDE] = "OemQuotes"
    };

    /// <summary>
    /// The text of a shortcut, such as "Ctrl+K, Ctrl+D", or null when it uses a key without a name.
    /// </summary>
    public static string? Of(CommandKeyBinding binding)
    {
        if (NameOf(binding.First) is not { } first)
        {
            return null;
        }

        if (binding.Second is not { } secondStroke)
        {
            return first;
        }

        return NameOf(secondStroke) is { } second ? $"{first}, {second}" : null;
    }

    private static string? NameOf(KeyStroke stroke)
    {
        if (KeyName(stroke.VirtualKey) is not { } key)
        {
            return null;
        }

        var control = stroke.Modifiers.HasFlag(KeyStrokeModifiers.Control) ? "Ctrl+" : "";
        var shift = stroke.Modifiers.HasFlag(KeyStrokeModifiers.Shift) ? "Shift+" : "";
        var alt = stroke.Modifiers.HasFlag(KeyStrokeModifiers.Alt) ? "Alt+" : "";
        return control + alt + shift + key;
    }

    private static string? KeyName(int key) => key switch
    {
        >= 'A' and <= 'Z'   => ((char)key).ToString(),
        >= '0' and <= '9'   => "D" + (char)key,
        >= 0x60 and <= 0x69 => "NumPad" + (key - 0x60),
        >= 0x70 and <= 0x87 => "F" + (key - 0x6F),
        _                   => Names.GetValueOrDefault(key)
    };
}
