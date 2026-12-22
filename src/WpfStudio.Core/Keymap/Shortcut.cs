namespace WpfStudio.Core.Keymap;

/// <summary>
/// A keyboard shortcut: one stroke ("F12", "Ctrl+Shift+F") or a two-key chord as Visual Studio has them
/// ("Ctrl+K, Ctrl+C": the first stroke waits for the second).
/// </summary>
public sealed record Shortcut(KeyStroke First, KeyStroke? Second = null)
{
    public bool IsChord => Second is not null;

    public override string ToString() => Second is { } second ? First + ", " + second : First.ToString();

    /// <summary>Reads "Ctrl+K, Ctrl+C", "Alt+Shift+T" or "F12". Null when the text is not a shortcut; <paramref name="error"/> says why.</summary>
    public static Shortcut? Parse(string? text, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The shortcut is empty.";
            return null;
        }
        var strokes = Split(text.Trim());
        if (strokes.Count > 2)
        {
            error = $"\"{text.Trim()}\" has more than two keys. A shortcut is one key or two.";
            return null;
        }
        var parsed = new List<KeyStroke>(2);
        foreach (var part in strokes)
        {
            if (!KeyStroke.TryParse(part, out var stroke))
            {
                error = $"\"{part.Trim()}\" is not a key this can read.";
                return null;
            }
            parsed.Add(stroke);
        }
        return new Shortcut(parsed[0], parsed.Count > 1 ? parsed[1] : null);
    }

    public static Shortcut? Parse(string? text) => Parse(text, out _);

    // Strokes are separated by a comma, but a comma right after "+" (or alone) is the comma key: "Ctrl+,, Ctrl+K".
    private static List<string> Split(string text)
    {
        var parts = new List<string>();
        int start = 0;
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] != ',') continue;
            var before = text[start..index].TrimEnd();
            if (before.Length == 0 || before.EndsWith('+')) continue;
            parts.Add(text[start..index]);
            start = index + 1;
        }
        parts.Add(text[start..]);
        return parts;
    }

    /// <summary>
    /// Why this shortcut cannot be used, or null when it can. A shortcut starts with Ctrl, Alt or Windows held, or with a
    /// function key, so it never takes a character from the editor; modifier keys alone are not keys of a shortcut.
    /// </summary>
    public string? Problem()
    {
        if (First.IsModifierKey || Second is { IsModifierKey: true }) return "Press a key together with the modifiers, not a modifier on its own.";
        if (!First.HasCommandModifier && !First.IsFunctionKey) return $"{First} would type a character. Start a shortcut with Ctrl, Alt or a function key.";
        if (IsChord && !First.HasCommandModifier) return $"A two-key shortcut starts with Ctrl or Alt held; {First} cannot start one.";
        return null;
    }
}
