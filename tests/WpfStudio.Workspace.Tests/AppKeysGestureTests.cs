using WpfStudio.Workspace.AppKeys;

namespace WpfStudio.Workspace.Tests;

/// <summary>Gesture text read as WPF's converters read it, WPF's rule for refused gestures, and the built-in gesture tables.</summary>
public sealed class AppKeysGestureTests
{
    private static AppKeysGesture Key(string text) =>
        AppKeysGestureText.TryParseKeyGesture(text, out var gesture, out var error) ? gesture : throw new InvalidOperationException(error);

    [Fact]
    public void KeyValuesAreThoseOfWpf()
    {
        // System.Windows.Input.Key: A is 44, D0 34, F1 90, Enter (Return) 6, OemPlus 141, OemClear 171.
        Assert.Equal("A", AppKeysGestureText.KeyName(44));
        Assert.Equal("D0", AppKeysGestureText.KeyName(34));
        Assert.Equal("F1", AppKeysGestureText.KeyName(90));
        Assert.Equal("F24", AppKeysGestureText.KeyName(113));
        Assert.Equal("Enter", AppKeysGestureText.KeyName(6));
        Assert.Equal("OemPlus", AppKeysGestureText.KeyName(141));
        Assert.Equal("OemClear", AppKeysGestureText.KeyName(171));
        Assert.Equal("LeftCtrl", AppKeysGestureText.KeyName(118));
        Assert.Null(AppKeysGestureText.KeyName(500));
    }

    [Theory]
    [InlineData("Ctrl+S", "Ctrl+S")]
    [InlineData(" ctrl + shift + s ", "Ctrl+Shift+S")]
    [InlineData("Shift+Alt+Control+X", "Ctrl+Alt+Shift+X")]
    [InlineData("Ctrl+Shift+S, Save everything", "Ctrl+Shift+S")]
    [InlineData("Ctrl+1", "Ctrl+1")]
    [InlineData("F5", "F5")]
    [InlineData("Alt+Del", "Alt+Delete")]
    [InlineData("Ctrl+Plus", "Ctrl+OemPlus")]
    [InlineData("Ctrl+Return", "Ctrl+Enter")]
    [InlineData("Esc", "Esc")]
    [InlineData("Ctrl+BS", "Ctrl+Backspace")]
    [InlineData("Windows+E", "Win+E")]
    [InlineData("Ctrl+65", "Ctrl+V")]
    [InlineData("Ctrl++", "Ctrl+")]
    public void GesturesAreReadAsKeyGestureConverterReadsThem(string text, string display) => Assert.Equal(display, Key(text).Display);

    [Theory]
    [InlineData("Ctrl+Sft+S", "\"Sft\" is not a modifier")]
    [InlineData("Ctrl+Foo", "\"Foo\" is not a key WPF knows")]
    [InlineData("Ctrl+é", "\"é\" is not a key WPF knows")]
    [InlineData("Ctrl+999", "999 is not the value of a key")]
    public void UnreadableGesturesSayWhy(string text, string error)
    {
        Assert.False(AppKeysGestureText.TryParseKeyGesture(text, out _, out var why));
        Assert.Equal(error, why);
    }

    [Fact]
    public void ModifiersAndMouseGesturesAreReadAsWpfReadsThem()
    {
        Assert.True(AppKeysGestureText.TryParseModifiers("Ctrl+", out var trailing, out _));
        Assert.Equal(AppKeysModifiers.Control, trailing);
        Assert.True(AppKeysGestureText.TryParseModifiers("control + ALT", out var both, out _));
        Assert.Equal(AppKeysModifiers.Control | AppKeysModifiers.Alt, both);
        Assert.False(AppKeysGestureText.TryParseModifiers("Super", out _, out _));
        Assert.True(AppKeysGestureText.TryParseMouseGesture("Ctrl+leftdoubleclick", out var mouse, out _));
        Assert.Equal("Ctrl+LeftDoubleClick", mouse.Display);
        Assert.True(mouse.IsMouse);
        Assert.False(AppKeysGestureText.TryParseMouseGesture("Ctrl+Tap", out _, out var error));
        Assert.Equal("\"Tap\" is not a mouse action", error);
    }

    [Theory]
    [InlineData("A", false)]
    [InlineData("Shift+A", false)]
    [InlineData("Shift+7", false)]
    [InlineData("Ctrl+A", true)]
    [InlineData("Alt+7", true)]
    [InlineData("Win+E", true)]
    [InlineData("F5", true)]
    [InlineData("NumPad1", true)]
    [InlineData("Delete", true)]
    [InlineData("Space", true)]
    [InlineData("Ctrl+LeftCtrl", false)]
    [InlineData("Alt+RightAlt", false)]
    [InlineData("Shift+LeftCtrl", true)]
    [InlineData("Ctrl+F5", true)]
    public void GesturesAreRefusedByKeyGestureIsValid(string text, bool valid)
    {
        var gesture = Key(text);
        Assert.Equal(valid, AppKeysGestureText.IsValid(gesture.Key, gesture.Modifiers));
    }

    [Fact]
    public void GestureTextsSortWithNumbersInOrder()
    {
        string[] texts = ["F10", "Ctrl+10", "F2", "Ctrl+2", "alt+b", "Alt+A"];
        Assert.Equal(["Alt+A", "alt+b", "Ctrl+2", "Ctrl+10", "F2", "F10"], texts.Order(Comparer<string>.Create(AppKeysGestureText.CompareNatural)));
    }

    [Theory]
    [InlineData("Save", "ApplicationCommands.Save")]
    [InlineData("ApplicationCommands.Save", "ApplicationCommands.Save")]
    [InlineData("Stop", "ApplicationCommands.Stop")]
    [InlineData("Delete", "ApplicationCommands.Delete")]
    [InlineData("Refresh", "NavigationCommands.Refresh")]
    [InlineData("MoveFocusUp", "ComponentCommands.MoveFocusUp")]
    [InlineData("ToggleBold", "EditingCommands.ToggleBold")]
    [InlineData("Play", "MediaCommands.Play")]
    [InlineData("EditingCommands.Delete", "EditingCommands.Delete")]
    [InlineData("local:Save", null)]
    [InlineData("ApplicationCommands.Bogus", null)]
    [InlineData("Bogus", null)]
    public void BuiltInCommandsResolveInCommandConverterOrder(string text, string? command) => Assert.Equal(command, AppKeysBuiltIns.Resolve(text));

    [Fact]
    public void BuiltInCommandsCarryWpfsGestures()
    {
        Assert.Equal(["Ctrl+C", "Ctrl+Insert"], AppKeysBuiltIns.GesturesOf("ApplicationCommands.Copy").Select(gesture => gesture.Display));
        Assert.Equal(["Ctrl+S"], AppKeysBuiltIns.GesturesOf("ApplicationCommands.Save").Select(gesture => gesture.Display));
        Assert.Equal(["Shift+F10", "Apps"], AppKeysBuiltIns.GesturesOf("ApplicationCommands.ContextMenu").Select(gesture => gesture.Display));
        Assert.Equal(["Alt+Left", "Backspace"], AppKeysBuiltIns.GesturesOf("NavigationCommands.BrowseBack").Select(gesture => gesture.Display));
        Assert.Equal(["Ctrl+PageDown"], AppKeysBuiltIns.GesturesOf("ComponentCommands.MoveFocusPageDown").Select(gesture => gesture.Display));
        Assert.Empty(AppKeysBuiltIns.GesturesOf("ApplicationCommands.SaveAs"));
        // EditingCommands carry none; the text editor binds them inside text controls.
        Assert.Empty(AppKeysBuiltIns.GesturesOf("EditingCommands.ToggleBold"));
        Assert.Equal(["Ctrl+B"], AppKeysBuiltIns.GesturesOf("EditingCommands.ToggleBold", inTextControls: true).Select(gesture => gesture.Display));
    }

    [Fact]
    public void ControlsHandleTheirOwnKeys()
    {
        Assert.Equal("undoes typing", AppKeysBuiltIns.Handles("TextBox", Key("Ctrl+Z")));
        Assert.Null(AppKeysBuiltIns.Handles("TextBox", Key("Ctrl+B")));
        Assert.Null(AppKeysBuiltIns.Handles("TextBox", Key("Ctrl+Shift+Z")));
        Assert.Equal("makes text bold", AppKeysBuiltIns.Handles("RichTextBox", Key("Ctrl+B")));
        Assert.NotNull(AppKeysBuiltIns.Handles("ListBox", Key("Ctrl+A")));
        Assert.NotNull(AppKeysBuiltIns.Handles("ListView", Key("Shift+End")));
        Assert.Equal("opens the list", AppKeysBuiltIns.Handles("ComboBox", Key("F4")));
        Assert.Null(AppKeysBuiltIns.Handles("ComboBox", Key("Ctrl+Z")));
        Assert.NotNull(AppKeysBuiltIns.Handles("ComboBox", Key("Ctrl+Z"), editable: true));
        Assert.Null(AppKeysBuiltIns.Handles("Button", Key("Ctrl+Z")));
    }
}
