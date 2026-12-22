namespace WpfStudio.Core.Keymap;

/// <summary>Modifier keys of a stroke. The values are those of WPF's ModifierKeys, so the window converts with a cast.</summary>
[Flags]
public enum KeyModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

/// <summary>
/// One key pressed with its modifiers, such as Ctrl+Shift+F. <see cref="Key"/> is the name of WPF's Key value in one
/// canonical spelling (WPF has several names for some keys, such as Return and Enter), so strokes compare by value.
/// </summary>
public readonly record struct KeyStroke
{
    public KeyStroke(string key, KeyModifiers modifiers = KeyModifiers.None)
    {
        Key = KeyNames.Canonical(key);
        Modifiers = modifiers;
    }

    public string Key { get; }
    public KeyModifiers Modifiers { get; }

    /// <summary>Ctrl, Alt or Windows is held: the stroke cannot type a character.</summary>
    public bool HasCommandModifier => (Modifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Windows)) != 0;
    public bool IsFunctionKey => KeyNames.IsFunctionKey(Key);
    /// <summary>A modifier pressed on its own, which is never a stroke of a shortcut.</summary>
    public bool IsModifierKey => KeyNames.IsModifierKey(Key);

    /// <summary>"Ctrl+Alt+Shift+Win+Key", with the key as printed on the keyboard ("Ctrl+,", "Alt+PgDn").</summary>
    public override string ToString()
    {
        var text = "";
        if ((Modifiers & KeyModifiers.Control) != 0) text += "Ctrl+";
        if ((Modifiers & KeyModifiers.Alt) != 0) text += "Alt+";
        if ((Modifiers & KeyModifiers.Shift) != 0) text += "Shift+";
        if ((Modifiers & KeyModifiers.Windows) != 0) text += "Win+";
        return text + KeyNames.Display(Key);
    }

    /// <summary>Reads one stroke as <see cref="ToString"/> writes it; also accepts WPF key names ("OemComma") and "Control".</summary>
    public static bool TryParse(string? text, out KeyStroke stroke)
    {
        stroke = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var rest = text.Trim();
        var modifiers = KeyModifiers.None;
        // Modifiers are read from the left, so the key itself may be "+" or contain spaces ("Num +").
        while (true)
        {
            var plus = rest.IndexOf('+', 1 < rest.Length ? 1 : 0);
            if (plus <= 0) break;
            var modifier = KeyNames.Modifier(rest[..plus].Trim());
            if (modifier == KeyModifiers.None) break;
            modifiers |= modifier;
            rest = rest[(plus + 1)..].Trim();
        }
        if (KeyNames.Parse(rest) is not { } key) return false;
        stroke = new KeyStroke(key, modifiers);
        return true;
    }
}

/// <summary>Names of WPF keys: the canonical spelling, the text printed on the key, and back.</summary>
public static class KeyNames
{
    // WPF gives these keys two names each (the same enum value); the first is the one kept.
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Enter"] = "Return", ["Prior"] = "PageUp", ["Next"] = "PageDown", ["Capital"] = "CapsLock", ["Snapshot"] = "PrintScreen",
        ["Oem1"] = "OemSemicolon", ["Oem2"] = "OemQuestion", ["Oem3"] = "OemTilde", ["Oem4"] = "OemOpenBrackets", ["Oem5"] = "OemPipe",
        ["Oem6"] = "OemCloseBrackets", ["Oem7"] = "OemQuotes", ["Oem102"] = "OemBackslash", ["HanguelMode"] = "KanaMode", ["HangulMode"] = "KanaMode",
    };

    // The text printed on the key (US layout), for the keys whose WPF name is not that text.
    private static readonly Dictionary<string, string> Printed = new(StringComparer.Ordinal)
    {
        ["Return"] = "Enter", ["Back"] = "Backspace", ["Escape"] = "Esc", ["PageUp"] = "PgUp", ["PageDown"] = "PgDn", ["Delete"] = "Del", ["Insert"] = "Ins",
        ["OemPlus"] = "=", ["OemMinus"] = "-", ["OemComma"] = ",", ["OemPeriod"] = ".", ["OemQuestion"] = "/", ["OemSemicolon"] = ";", ["OemQuotes"] = "'",
        ["OemOpenBrackets"] = "[", ["OemCloseBrackets"] = "]", ["OemPipe"] = "\\", ["OemTilde"] = "`",
        ["Add"] = "Num +", ["Subtract"] = "Num -", ["Multiply"] = "Num *", ["Divide"] = "Num /", ["Decimal"] = "Num .",
        ["Up"] = "Up", ["Down"] = "Down", ["Left"] = "Left", ["Right"] = "Right",
    };

    private static readonly Dictionary<string, string> FromPrinted = BuildFromPrinted();

    private static Dictionary<string, string> BuildFromPrinted()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, text) in Printed) map[text] = key;
        for (var digit = 0; digit <= 9; digit++)
        {
            map[digit.ToString(System.Globalization.CultureInfo.InvariantCulture)] = "D" + digit;
            map["Num " + digit] = "NumPad" + digit;
        }
        map["Escape"] = "Escape";
        map["Delete"] = "Delete";
        map["Insert"] = "Insert";
        map["Backspace"] = "Back";
        map["+"] = "Add";
        map["Plus"] = "OemPlus";
        map["Minus"] = "OemMinus";
        map["PageUp"] = "PageUp";
        map["PageDown"] = "PageDown";
        map["Spacebar"] = "Space";
        return map;
    }

    // Names that are keys on their own; anything else must look like a WPF key name to be accepted.
    private static readonly HashSet<string> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        "Space", "Tab", "Home", "End", "Pause", "Apps", "Scroll", "NumLock", "CapsLock", "PrintScreen", "Clear", "OemBackslash", "Cancel", "Sleep",
        "BrowserBack", "BrowserForward", "BrowserRefresh", "BrowserSearch", "BrowserHome", "VolumeMute", "VolumeDown", "VolumeUp",
        "MediaNextTrack", "MediaPreviousTrack", "MediaStop", "MediaPlayPause", "KanaMode",
        "LeftCtrl", "RightCtrl", "LeftShift", "RightShift", "LeftAlt", "RightAlt", "LWin", "RWin", "System",
    };

    /// <summary>The kept spelling of a WPF key name.</summary>
    public static string Canonical(string key)
    {
        if (string.IsNullOrEmpty(key)) return "";
        if (Aliases.TryGetValue(key, out var alias)) return alias;
        return key;
    }

    public static string Display(string key) => Printed.TryGetValue(key, out var text) ? text : key.Length == 2 && key[0] == 'D' && char.IsAsciiDigit(key[1]) ? key[1..] : key.StartsWith("NumPad", StringComparison.Ordinal) && key.Length == 7 ? "Num " + key[6] : key;

    public static bool IsFunctionKey(string key) => key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key.AsSpan(1), out var number) && number is >= 1 and <= 24;

    public static bool IsModifierKey(string key) => key is "LeftCtrl" or "RightCtrl" or "LeftShift" or "RightShift" or "LeftAlt" or "RightAlt" or "LWin" or "RWin" or "System";

    /// <summary>A modifier's name as written in a shortcut ("Ctrl", "Control", "Alt", "Shift", "Win"), or None.</summary>
    public static KeyModifiers Modifier(string text) => text.ToUpperInvariant() switch
    {
        "CTRL" or "CONTROL" => KeyModifiers.Control,
        "ALT" => KeyModifiers.Alt,
        "SHIFT" => KeyModifiers.Shift,
        "WIN" or "WINDOWS" => KeyModifiers.Windows,
        _ => KeyModifiers.None,
    };

    /// <summary>The canonical key for a printed text or a WPF key name, or null for text that names no key.</summary>
    public static string? Parse(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return null;
        if (FromPrinted.TryGetValue(text, out var printed)) return printed;
        if (Aliases.TryGetValue(text, out var alias)) return alias;
        if (text.Length == 1 && char.IsAsciiLetter(text[0])) return text.ToUpperInvariant();
        if (text.Length is 2 or 3 && (text[0] is 'F' or 'f') && IsFunctionKey("F" + text[1..])) return "F" + text[1..];
        if (text.Length == 2 && (text[0] is 'D' or 'd') && char.IsAsciiDigit(text[1])) return "D" + text[1];
        if (text.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase) && text.Length == 7 && char.IsAsciiDigit(text[6])) return "NumPad" + text[6];
        if (Printed.Keys.FirstOrDefault(key => key.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } wpfName) return wpfName;
        return Named.FirstOrDefault(name => name.Equals(text, StringComparison.OrdinalIgnoreCase)) is { } named ? Canonical(named) : null;
    }
}
