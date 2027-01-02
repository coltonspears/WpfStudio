namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// A key of a shortcut.
/// </summary>
public readonly struct Key : IEquatable<Key>
{
    private readonly string _name;

    internal Key(string name)
    {
        _name = name;
    }

    public static Key A => new("A");

    public static Key B => new("B");

    public static Key C => new("C");

    public static Key D => new("D");

    public static Key E => new("E");

    public static Key F => new("F");

    public static Key G => new("G");

    public static Key H => new("H");

    public static Key I => new("I");

    public static Key J => new("J");

    public static Key K => new("K");

    public static Key L => new("L");

    public static Key M => new("M");

    public static Key N => new("N");

    public static Key O => new("O");

    public static Key P => new("P");

    public static Key Q => new("Q");

    public static Key R => new("R");

    public static Key S => new("S");

    public static Key T => new("T");

    public static Key U => new("U");

    public static Key V => new("V");

    public static Key W => new("W");

    public static Key X => new("X");

    public static Key Y => new("Y");

    public static Key Z => new("Z");

    public static Key D0 => new("D0");

    public static Key D1 => new("D1");

    public static Key D2 => new("D2");

    public static Key D3 => new("D3");

    public static Key D4 => new("D4");

    public static Key D5 => new("D5");

    public static Key D6 => new("D6");

    public static Key D7 => new("D7");

    public static Key D8 => new("D8");

    public static Key D9 => new("D9");

    public static Key F1 => new("F1");

    public static Key F2 => new("F2");

    public static Key F3 => new("F3");

    public static Key F4 => new("F4");

    public static Key F5 => new("F5");

    public static Key F6 => new("F6");

    public static Key F7 => new("F7");

    public static Key F8 => new("F8");

    public static Key F9 => new("F9");

    public static Key F10 => new("F10");

    public static Key F11 => new("F11");

    public static Key F12 => new("F12");

    public static Key F13 => new("F13");

    public static Key F14 => new("F14");

    public static Key F15 => new("F15");

    public static Key F16 => new("F16");

    public static Key Backspace => new("Backspace");

    public static Key Break => new("Break");

    public static Key CapsLock => new("CapsLock");

    public static Key Clear => new("Clear");

    public static Key Delete => new("Delete");

    public static Key Down => new("Down");

    public static Key End => new("End");

    public static Key Enter => new("Enter");

    public static Key Escape => new("Escape");

    public static Key Help => new("Help");

    public static Key Home => new("Home");

    public static Key Insert => new("Insert");

    public static Key Left => new("Left");

    public static Key None => new("None");

    public static Key NumLock => new("NumLock");

    public static Key PageDown => new("PageDown");

    public static Key PageUp => new("PageUp");

    public static Key Period => new("Period");

    public static Key PrintScreen => new("PrintScreen");

    public static Key Right => new("Right");

    public static Key ScrollLock => new("ScrollLock");

    public static Key Space => new("Space");

    public static Key Tab => new("Tab");

    public static Key Up => new("Up");

    public static Key VK_F1 => new("VK_F1");

    public static Key VK_F2 => new("VK_F2");

    public static Key VK_F3 => new("VK_F3");

    public static Key VK_F4 => new("VK_F4");

    public static Key VK_F5 => new("VK_F5");

    public static Key VK_F6 => new("VK_F6");

    public static Key VK_F7 => new("VK_F7");

    public static Key VK_F8 => new("VK_F8");

    public static Key VK_F9 => new("VK_F9");

    public static Key VK_F10 => new("VK_F10");

    public static Key VK_F11 => new("VK_F11");

    public static Key VK_F12 => new("VK_F12");

    public static Key VK_F13 => new("VK_F13");

    public static Key VK_F14 => new("VK_F14");

    public static Key VK_F15 => new("VK_F15");

    public static Key VK_F16 => new("VK_F16");

    public static Key VK_F17 => new("VK_F17");

    public static Key VK_F18 => new("VK_F18");

    public static Key VK_F19 => new("VK_F19");

    public static Key VK_F20 => new("VK_F20");

    public static Key VK_F21 => new("VK_F21");

    public static Key VK_F22 => new("VK_F22");

    public static Key VK_F23 => new("VK_F23");

    public static Key VK_F24 => new("VK_F24");

    public static Key VK_0 => new("VK_0");

    public static Key VK_1 => new("VK_1");

    public static Key VK_2 => new("VK_2");

    public static Key VK_3 => new("VK_3");

    public static Key VK_4 => new("VK_4");

    public static Key VK_5 => new("VK_5");

    public static Key VK_6 => new("VK_6");

    public static Key VK_7 => new("VK_7");

    public static Key VK_8 => new("VK_8");

    public static Key VK_9 => new("VK_9");

    public static Key VK_ACCEPT => new("VK_ACCEPT");

    public static Key VK_ADD => new("VK_ADD");

    public static Key VK_APPS => new("VK_APPS");

    public static Key VK_ATTN => new("VK_ATTN");

    public static Key VK_BACK => new("VK_BACK");

    public static Key VK_BROWSER_BACK => new("VK_BROWSER_BACK");

    public static Key VK_BROWSER_FAVORITES => new("VK_BROWSER_FAVORITES");

    public static Key VK_BROWSER_FORWARD => new("VK_BROWSER_FORWARD");

    public static Key VK_BROWSER_HOME => new("VK_BROWSER_HOME");

    public static Key VK_BROWSER_REFRESH => new("VK_BROWSER_REFRESH");

    public static Key VK_BROWSER_SEARCH => new("VK_BROWSER_SEARCH");

    public static Key VK_BROWSER_STOP => new("VK_BROWSER_STOP");

    public static Key VK_CANCEL => new("VK_CANCEL");

    public static Key VK_CAPITAL => new("VK_CAPITAL");

    public static Key VK_CLEAR => new("VK_CLEAR");

    public static Key VK_CONVERT => new("VK_CONVERT");

    public static Key VK_CRSEL => new("VK_CRSEL");

    public static Key VK_DECIMAL => new("VK_DECIMAL");

    public static Key VK_DELETE => new("VK_DELETE");

    public static Key VK_DIVIDE => new("VK_DIVIDE");

    public static Key VK_DOWN => new("VK_DOWN");

    public static Key VK_END => new("VK_END");

    public static Key VK_EREOF => new("VK_EREOF");

    public static Key VK_ESCAPE => new("VK_ESCAPE");

    public static Key VK_EXECUTE => new("VK_EXECUTE");

    public static Key VK_EXSEL => new("VK_EXSEL");

    public static Key VK_FINAL => new("VK_FINAL");

    public static Key VK_HANGUEL => new("VK_HANGUEL");

    public static Key VK_HANGUL => new("VK_HANGUL");

    public static Key VK_HANJA => new("VK_HANJA");

    public static Key VK_HELP => new("VK_HELP");

    public static Key VK_HOME => new("VK_HOME");

    public static Key VK_INSERT => new("VK_INSERT");

    public static Key VK_JUNJA => new("VK_JUNJA");

    public static Key VK_KANA => new("VK_KANA");

    public static Key VK_KANJI => new("VK_KANJI");

    public static Key VK_LAUNCH_APP1 => new("VK_LAUNCH_APP1");

    public static Key VK_LAUNCH_APP2 => new("VK_LAUNCH_APP2");

    public static Key VK_LAUNCH_MAIL => new("VK_LAUNCH_MAIL");

    public static Key VK_LAUNCH_MEDIA_SELECT => new("VK_LAUNCH_MEDIA_SELECT");

    public static Key VK_LBUTTON => new("VK_LBUTTON");

    public static Key VK_LEFT => new("VK_LEFT");

    public static Key VK_LMENU => new("VK_LMENU");

    public static Key VK_LWIN => new("VK_LWIN");

    public static Key VK_MBUTTON => new("VK_MBUTTON");

    public static Key VK_MEDIA_NEXT_TRACK => new("VK_MEDIA_NEXT_TRACK");

    public static Key VK_MEDIA_PLAY_PAUSE => new("VK_MEDIA_PLAY_PAUSE");

    public static Key VK_MEDIA_PREV_TRACK => new("VK_MEDIA_PREV_TRACK");

    public static Key VK_MEDIA_STOP => new("VK_MEDIA_STOP");

    public static Key VK_MODECHANGE => new("VK_MODECHANGE");

    public static Key VK_MULTIPLY => new("VK_MULTIPLY");

    public static Key VK_NEXT => new("VK_NEXT");

    public static Key VK_NONAME => new("VK_NONAME");

    public static Key VK_NONCONVERT => new("VK_NONCONVERT");

    public static Key VK_NUMLOCK => new("VK_NUMLOCK");

    public static Key VK_NUMPAD0 => new("VK_NUMPAD0");

    public static Key VK_NUMPAD1 => new("VK_NUMPAD1");

    public static Key VK_NUMPAD2 => new("VK_NUMPAD2");

    public static Key VK_NUMPAD3 => new("VK_NUMPAD3");

    public static Key VK_NUMPAD4 => new("VK_NUMPAD4");

    public static Key VK_NUMPAD5 => new("VK_NUMPAD5");

    public static Key VK_NUMPAD6 => new("VK_NUMPAD6");

    public static Key VK_NUMPAD7 => new("VK_NUMPAD7");

    public static Key VK_NUMPAD8 => new("VK_NUMPAD8");

    public static Key VK_NUMPAD9 => new("VK_NUMPAD9");

    public static Key VK_OEM_1 => new("VK_OEM_1");

    public static Key VK_OEM_102 => new("VK_OEM_102");

    public static Key VK_OEM_2 => new("VK_OEM_2");

    public static Key VK_OEM_3 => new("VK_OEM_3");

    public static Key VK_OEM_4 => new("VK_OEM_4");

    public static Key VK_OEM_5 => new("VK_OEM_5");

    public static Key VK_OEM_6 => new("VK_OEM_6");

    public static Key VK_OEM_7 => new("VK_OEM_7");

    public static Key VK_OEM_8 => new("VK_OEM_8");

    public static Key VK_OEM_CLEAR => new("VK_OEM_CLEAR");

    public static Key VK_OEM_COMMA => new("VK_OEM_COMMA");

    public static Key VK_OEM_MINUS => new("VK_OEM_MINUS");

    public static Key VK_OEM_PERIOD => new("VK_OEM_PERIOD");

    public static Key VK_OEM_PLUS => new("VK_OEM_PLUS");

    public static Key VK_PA1 => new("VK_PA1");

    public static Key VK_PACKET => new("VK_PACKET");

    public static Key VK_PAUSE => new("VK_PAUSE");

    public static Key VK_PLAY => new("VK_PLAY");

    public static Key VK_PRINT => new("VK_PRINT");

    public static Key VK_PRIOR => new("VK_PRIOR");

    public static Key VK_PROCESSKEY => new("VK_PROCESSKEY");

    public static Key VK_RBUTTON => new("VK_RBUTTON");

    public static Key VK_RETURN => new("VK_RETURN");

    public static Key VK_RIGHT => new("VK_RIGHT");

    public static Key VK_RMENU => new("VK_RMENU");

    public static Key VK_RWIN => new("VK_RWIN");

    public static Key VK_SCROLL => new("VK_SCROLL");

    public static Key VK_SELECT => new("VK_SELECT");

    public static Key VK_SEPARATOR => new("VK_SEPARATOR");

    public static Key VK_SLEEP => new("VK_SLEEP");

    public static Key VK_SNAPSHOT => new("VK_SNAPSHOT");

    public static Key VK_SPACE => new("VK_SPACE");

    public static Key VK_SUBTRACT => new("VK_SUBTRACT");

    public static Key VK_TAB => new("VK_TAB");

    public static Key VK_UP => new("VK_UP");

    public static Key VK_VOLUME_DOWN => new("VK_VOLUME_DOWN");

    public static Key VK_VOLUME_MUTE => new("VK_VOLUME_MUTE");

    public static Key VK_VOLUME_UP => new("VK_VOLUME_UP");

    public static Key VK_XBUTTON1 => new("VK_XBUTTON1");

    public static Key VK_XBUTTON2 => new("VK_XBUTTON2");

    public static Key VK_ZOOM => new("VK_ZOOM");

    public static implicit operator string(Key value) => value.ToString();

    public static bool operator ==(Key left, Key right) => left.Equals(right);

    public static bool operator !=(Key left, Key right) => !left.Equals(right);

    public bool Equals(Key other) => ToString() == other.ToString();

    public override bool Equals(object obj) => obj is Key other && Equals(other);

    public override int GetHashCode() => ToString().GetHashCode(StringComparison.Ordinal);

    public override string ToString() => _name ?? "";
}
