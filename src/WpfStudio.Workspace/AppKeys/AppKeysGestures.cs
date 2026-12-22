using System.Globalization;

namespace WpfStudio.Workspace.AppKeys;

/// <summary>The modifier keys of a gesture, with the values WPF's <c>ModifierKeys</c> has.</summary>
[Flags]
public enum AppKeysModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

/// <summary>
/// A key or mouse gesture as WPF reads it. <paramref name="Key"/> is the value of WPF's <c>Key</c> for a key gesture and of its
/// <c>MouseAction</c> for a mouse gesture, so two gestures are equal exactly when WPF matches the same input with them.
/// </summary>
public sealed record AppKeysGesture(int Key, AppKeysModifiers Modifiers, bool IsMouse = false)
{
    /// <summary>"Ctrl+Shift+S", "F5", "Ctrl+LeftClick": the text WPF reads back as this gesture.</summary>
    public string Display => AppKeysGestureText.Display(this);
    public override string ToString() => Display;
}

/// <summary>
/// Reads gesture, key, modifier and mouse action text exactly as WPF's type converters do (<c>KeyGestureConverter</c>,
/// <c>KeyConverter</c>, <c>ModifierKeysConverter</c>, <c>MouseGestureConverter</c>, <c>MouseActionConverter</c>), and knows which
/// gestures WPF refuses. Nothing here loads WPF, so it runs anywhere.
/// </summary>
public static class AppKeysGestureText
{
    /// <summary>The highest value of WPF's <c>Key</c> (<c>DeadCharProcessed</c>); <c>OemClear</c> (171) is the last that names a key.</summary>
    internal const int LastKey = 172;
    internal const int D0 = 34, A = 44, Z = 69, NumPad0 = 74, Divide = 89, F1 = 90, F24 = 113, LeftCtrl = 118, RightAlt = 121, LWin = 70, RWin = 71;
    internal const int Back = 2, Enter = 6, Escape = 13, Space = 18, PageUp = 19, PageDown = 20, End = 21, Home = 22, Left = 23, Up = 24, Right = 25, Down = 26;
    internal const int Insert = 31, Delete = 32, Apps = 72, Tab = 3, OemPlus = 141, OemOpenBrackets = 149, OemCloseBrackets = 151, Oem2 = 145, Oem5 = 150;
    internal const int Cancel = 1, LineFeed = 4, BrowserHome = 128, BrowserStop = 125;

    /// <summary>One name per value of WPF's <c>Key</c>; where WPF has two names for a value, the one people say.</summary>
    private static readonly string[] Names = BuildNames();
    /// <summary>Every name of WPF's <c>Key</c>, aliases included, as <c>Enum.Parse</c> accepts them (case does not matter).</summary>
    private static readonly Dictionary<string, int> EnumNames = BuildEnumNames();

    /// <summary>The words <c>KeyConverter</c> reads before it falls back to the enum's names.</summary>
    private static readonly Dictionary<string, int> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["BS"] = Back, ["Alt"] = 120, ["Del"] = Delete, ["Esc"] = Escape, ["F10"] = 99, ["F11"] = 100, ["F12"] = 101, ["INS"] = Insert, ["Pa1"] = 170,
        ["Win"] = LWin, ["Apps"] = Apps, ["Attn"] = 163, ["BKSP"] = Back, ["Ctrl"] = LeftCtrl, ["PGDN"] = PageDown, ["PGUP"] = PageUp, ["Pipe"] = 150,
        ["Play"] = 167, ["Plus"] = OemPlus, ["Zoom"] = 168, ["Break"] = Cancel, ["Comma"] = 142, ["CrSel"] = 164, ["Enter"] = Enter, ["ExSel"] = 165,
        ["Minus"] = 143, ["PRTSC"] = 30, ["Shift"] = 116, ["Tilde"] = 146, ["Finish"] = 158, ["Period"] = 144, ["Quotes"] = 152, ["Control"] = LeftCtrl,
        ["LeftAlt"] = 120, ["Windows"] = LWin, ["EraseEof"] = 166, ["LeftCtrl"] = LeftCtrl, ["Question"] = Oem2, ["RightAlt"] = RightAlt,
        ["Backslash"] = 154, ["Backspace"] = Back, ["LeftShift"] = 116, ["RightCtrl"] = 119, ["Semicolon"] = 140, ["RightShift"] = 117,
        ["Application"] = Apps, ["LeftWindows"] = LWin, ["OpenBrackets"] = OemOpenBrackets, ["RightWindows"] = RWin, ["CloseBrackets"] = OemCloseBrackets,
    };

    private static readonly string[] MouseActions = ["None", "LeftClick", "RightClick", "MiddleClick", "WheelClick", "LeftDoubleClick", "RightDoubleClick", "MiddleDoubleClick"];

    private static string[] BuildNames()
    {
        var names = new string[LastKey + 1];
        string[] first = ["None", "Cancel", "Back", "Tab", "LineFeed", "Clear", "Enter", "Pause", "CapsLock", "KanaMode", "JunjaMode", "FinalMode", "HanjaMode",
            "Escape", "ImeConvert", "ImeNonConvert", "ImeAccept", "ImeModeChange", "Space", "PageUp", "PageDown", "End", "Home", "Left", "Up", "Right", "Down",
            "Select", "Print", "Execute", "PrintScreen", "Insert", "Delete", "Help"];
        first.CopyTo(names, 0);
        for (var i = 0; i < 10; i++) names[D0 + i] = "D" + i.ToString(CultureInfo.InvariantCulture);
        for (var i = 0; i < 26; i++) names[A + i] = ((char)('A' + i)).ToString();
        string[] windows = ["LWin", "RWin", "Apps", "Sleep"];
        windows.CopyTo(names, LWin);
        for (var i = 0; i < 10; i++) names[NumPad0 + i] = "NumPad" + i.ToString(CultureInfo.InvariantCulture);
        string[] pad = ["Multiply", "Add", "Separator", "Subtract", "Decimal", "Divide"];
        pad.CopyTo(names, 84);
        for (var i = 0; i < 24; i++) names[F1 + i] = "F" + (i + 1).ToString(CultureInfo.InvariantCulture);
        string[] rest = ["NumLock", "Scroll", "LeftShift", "RightShift", "LeftCtrl", "RightCtrl", "LeftAlt", "RightAlt", "BrowserBack", "BrowserForward",
            "BrowserRefresh", "BrowserStop", "BrowserSearch", "BrowserFavorites", "BrowserHome", "VolumeMute", "VolumeDown", "VolumeUp", "MediaNextTrack",
            "MediaPreviousTrack", "MediaStop", "MediaPlayPause", "LaunchMail", "SelectMedia", "LaunchApplication1", "LaunchApplication2", "OemSemicolon",
            "OemPlus", "OemComma", "OemMinus", "OemPeriod", "OemQuestion", "OemTilde", "AbntC1", "AbntC2", "OemOpenBrackets", "OemPipe", "OemCloseBrackets",
            "OemQuotes", "Oem8", "OemBackslash", "ImeProcessed", "System", "OemAttn", "OemFinish", "OemCopy", "OemAuto", "OemEnlw", "OemBackTab", "Attn",
            "CrSel", "ExSel", "EraseEof", "Play", "Zoom", "NoName", "Pa1", "OemClear", "DeadCharProcessed"];
        rest.CopyTo(names, 114);
        return names;
    }

    private static Dictionary<string, int> BuildEnumNames()
    {
        var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Names.Length; i++) names[Names[i]] = i;
        (string Name, int Key)[] aliases = [("Return", Enter), ("Capital", 8), ("HangulMode", 9), ("KanjiMode", 12), ("Prior", PageUp), ("Next", PageDown),
            ("Snapshot", 30), ("Oem1", 140), ("Oem2", Oem2), ("Oem3", 146), ("Oem4", OemOpenBrackets), ("Oem5", Oem5), ("Oem6", OemCloseBrackets),
            ("Oem7", 152), ("Oem102", 154), ("DbeAlphanumeric", 157), ("DbeKatakana", 158), ("DbeHiragana", 159), ("DbeSbcsChar", 160), ("DbeDbcsChar", 161),
            ("DbeRoman", 162), ("DbeNoRoman", 163), ("DbeEnterWordRegisterMode", 164), ("DbeEnterImeConfigureMode", 165), ("DbeFlushString", 166),
            ("DbeCodeInput", 167), ("DbeNoCodeInput", 168), ("DbeDetermineString", 169), ("DbeEnterDialogConversionMode", 170)];
        foreach (var (name, key) in aliases) names[name] = key;
        return names;
    }

    /// <summary>The name of a key value, such as "S", "D1", "F5" or "OemPlus"; null for a value WPF does not define.</summary>
    public static string? KeyName(int key) => key >= 0 && key < Names.Length ? Names[key] : null;

    /// <summary>A key as <c>KeyConverter</c> writes it: "1" for D1, "Esc", "Backspace"; the name otherwise.</summary>
    public static string KeyDisplay(int key) => key switch
    {
        0 => "",
        >= D0 and <= D0 + 9 => ((char)('0' + key - D0)).ToString(),
        Back => "Backspace",
        LineFeed => "Clear",
        Escape => "Esc",
        _ => KeyName(key) ?? key.ToString(CultureInfo.InvariantCulture),
    };

    public static string ModifiersDisplay(AppKeysModifiers modifiers)
    {
        var parts = new List<string>(4);
        if (modifiers.HasFlag(AppKeysModifiers.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(AppKeysModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(AppKeysModifiers.Windows)) parts.Add("Win");
        if (modifiers.HasFlag(AppKeysModifiers.Shift)) parts.Add("Shift");
        return string.Join('+', parts);
    }

    public static string MouseActionName(int action) => action >= 0 && action < MouseActions.Length ? MouseActions[action] : action.ToString(CultureInfo.InvariantCulture);

    internal static string Display(AppKeysGesture gesture)
    {
        var key = gesture.IsMouse ? MouseActionName(gesture.Key) : KeyDisplay(gesture.Key);
        var modifiers = ModifiersDisplay(gesture.Modifiers);
        return modifiers.Length == 0 ? key : key.Length == 0 ? modifiers + "+" : modifiers + "+" + key;
    }

    /// <summary>
    /// Whether WPF lets this key and these modifiers make a <c>KeyGesture</c>. It is <c>KeyGesture.IsValid</c> in the reference source:
    /// function keys F1 to F24 and the number pad keys (NumPad0 to NumPad9, Multiply, Add, Separator, Subtract, Decimal, Divide) are
    /// always allowed. Any other key with Ctrl, Alt or Windows among the modifiers is allowed, except LeftCtrl, RightCtrl, LeftAlt,
    /// RightAlt, LWin and RWin themselves. Without Ctrl, Alt or Windows (no modifier, or Shift alone), the letters A to Z and the
    /// digits 0 to 9 are refused, since they are typing; every other key is allowed. The public constructors of <c>KeyGesture</c>
    /// and <c>KeyBinding(ICommand, Key, ModifierKeys)</c>, and <c>KeyGestureConverter</c> (a <c>Gesture="…"</c> attribute), check it
    /// and throw <c>NotSupportedException</c>. Setting <c>KeyBinding.Key</c> and <c>KeyBinding.Modifiers</c> one by one does not:
    /// that path builds its gesture without the check, so <c>&lt;KeyBinding Key="A"/&gt;</c> loads and fires on a plain A.
    /// </summary>
    public static bool IsValid(int key, AppKeysModifiers modifiers)
    {
        if (key is >= F1 and <= F24 or >= NumPad0 and <= Divide) return true;
        if ((modifiers & (AppKeysModifiers.Control | AppKeysModifiers.Alt | AppKeysModifiers.Windows)) != 0)
            return key is not (LeftCtrl or 119 or 120 or RightAlt or LWin or RWin);
        return !IsLetterOrDigit(key);
    }

    /// <summary>Why <see cref="IsValid"/> refuses a gesture, in words; empty when it does not.</summary>
    public static string WhyInvalid(int key, AppKeysModifiers modifiers) =>
        IsValid(key, modifiers) ? ""
        : IsLetterOrDigit(key) ? "a letter or digit needs Ctrl, Alt or Windows, because without them it is typing"
        : "Ctrl, Alt or Windows cannot be the key of a gesture whose modifiers hold Ctrl, Alt or Windows";

    internal static bool IsLetterOrDigit(int key) => key is >= D0 and <= D0 + 9 or >= A and <= Z;

    /// <summary>Reads a key name as <c>KeyConverter</c> does; the text is trimmed first. Empty text is <c>None</c>.</summary>
    public static bool TryParseKey(string text, out int key, out string error)
    {
        var token = text.Trim();
        key = 0;
        error = "";
        if (token.Length == 0) return true;
        var first = token[0];
        if (first is >= 'a' and <= 'z') first = (char)(first ^ 0x20);
        if (token.Length == 1 && char.IsLetterOrDigit(first))
        {
            if (char.IsAsciiDigit(first))
            {
                key = D0 + first - '0';
                return true;
            }
            if (char.IsAsciiLetterUpper(first))
            {
                key = A + first - 'A';
                return true;
            }
            error = $"\"{token}\" is not a key WPF knows";
            return false;
        }
        if (token.Length == 2 && first == 'F' && token[1] is > '0' and <= '9')
        {
            key = F1 + token[1] - '1';
            return true;
        }
        if (Words.TryGetValue(token, out key)) return true;
        return TryEnumKey(token, out key, out error);
    }

    /// <summary>A name or number of WPF's <c>Key</c>, as <c>Enum.Parse</c> reads it and as C# writes <c>Key.X</c>.</summary>
    internal static bool TryEnumKey(string token, out int key, out string error)
    {
        error = "";
        if (EnumNames.TryGetValue(token, out key)) return true;
        if (int.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out key))
        {
            // Enum.Parse takes any number, but a gesture refuses a value that names no key.
            if (key >= 0 && key <= LastKey) return true;
            error = $"{token} is not the value of a key";
            return false;
        }
        error = $"\"{token}\" is not a key WPF knows";
        key = 0;
        return false;
    }

    /// <summary>
    /// Reads modifiers as <c>ModifierKeysConverter</c> does: names joined with +, each trimmed, case ignored. An empty part ends the
    /// list ("Ctrl+" is Ctrl), as WPF reads it.
    /// </summary>
    public static bool TryParseModifiers(string text, out AppKeysModifiers modifiers, out string error)
    {
        modifiers = AppKeysModifiers.None;
        error = "";
        var token = text.Trim();
        if (token.Length == 0) return true;
        foreach (var raw in token.Split('+'))
        {
            var part = raw.Trim();
            if (part.Length == 0) break;
            if (part.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) || part.Equals("Control", StringComparison.OrdinalIgnoreCase)) modifiers |= AppKeysModifiers.Control;
            else if (part.Equals("Win", StringComparison.OrdinalIgnoreCase) || part.Equals("Windows", StringComparison.OrdinalIgnoreCase)) modifiers |= AppKeysModifiers.Windows;
            else if (part.Equals("Alt", StringComparison.OrdinalIgnoreCase)) modifiers |= AppKeysModifiers.Alt;
            else if (part.Equals("Shift", StringComparison.OrdinalIgnoreCase)) modifiers |= AppKeysModifiers.Shift;
            else
            {
                error = $"\"{part}\" is not a modifier";
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Reads a key gesture as <c>KeyGestureConverter</c> does: text after the first comma is the display string; the key is after
    /// the last +, the modifiers before it. Whether WPF then accepts the gesture is <see cref="IsValid"/>, which the converter checks
    /// and this does not.
    /// </summary>
    public static bool TryParseKeyGesture(string text, out AppKeysGesture gesture, out string error)
    {
        gesture = new(0, AppKeysModifiers.None);
        var full = text.Trim();
        if (full.Length == 0)
        {
            error = "";
            return true;
        }
        var comma = full.IndexOf(',', StringComparison.Ordinal);
        if (comma >= 0) full = full[..comma].Trim();
        var plus = full.LastIndexOf('+');
        var (modifierText, keyText) = plus >= 0 ? (full[..plus], full[(plus + 1)..]) : ("", full);
        if (!TryParseKey(keyText, out var key, out error)) return false;
        if (!TryParseModifiers(modifierText, out var modifiers, out error)) return false;
        gesture = new(key, modifiers);
        return true;
    }

    /// <summary>Reads a mouse action as <c>MouseActionConverter</c> does: one of its eight names, case ignored; empty is None.</summary>
    public static bool TryParseMouseAction(string text, out int action, out string error)
    {
        var token = text.Trim();
        error = "";
        if (token.Length == 0)
        {
            action = 0;
            return true;
        }
        action = Array.FindIndex(MouseActions, name => name.Equals(token, StringComparison.OrdinalIgnoreCase));
        if (action >= 0) return true;
        action = 0;
        error = $"\"{token}\" is not a mouse action";
        return false;
    }

    /// <summary>Reads a mouse gesture as <c>MouseGestureConverter</c> does: the action after the last +, modifiers before it.</summary>
    public static bool TryParseMouseGesture(string text, out AppKeysGesture gesture, out string error)
    {
        gesture = new(0, AppKeysModifiers.None, IsMouse: true);
        var full = text.Trim();
        if (full.Length == 0)
        {
            error = "";
            return true;
        }
        var plus = full.LastIndexOf('+');
        var (modifierText, actionText) = plus >= 0 ? (full[..plus], full[(plus + 1)..]) : ("", full);
        if (!TryParseMouseAction(actionText, out var action, out error)) return false;
        if (!TryParseModifiers(modifierText, out var modifiers, out error)) return false;
        gesture = new(action, modifiers, IsMouse: true);
        return true;
    }

    /// <summary>The gesture for an access key letter or digit: Alt and the key. Null for a character no key stands for.</summary>
    public static AppKeysGesture? AccessKeyGesture(char letter) => letter switch
    {
        >= 'A' and <= 'Z' => new(A + letter - 'A', AppKeysModifiers.Alt),
        >= 'a' and <= 'z' => new(A + letter - 'a', AppKeysModifiers.Alt),
        >= '0' and <= '9' => new(D0 + letter - '0', AppKeysModifiers.Alt),
        _ => null,
    };

    /// <summary>Compares gesture texts so that F2 comes before F10 and Ctrl+2 before Ctrl+10.</summary>
    public static int CompareNatural(string? x, string? y)
    {
        x ??= "";
        y ??= "";
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                int si = i, sj = j;
                while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                var byLength = a.Length.CompareTo(b.Length);
                if (byLength != 0) return byLength;
                var byDigits = string.CompareOrdinal(a, b);
                if (byDigits != 0) return byDigits;
                continue;
            }
            var byChar = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
            if (byChar != 0) return byChar;
            i++;
            j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
