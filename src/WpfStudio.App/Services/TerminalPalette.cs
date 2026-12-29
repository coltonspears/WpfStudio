using System.Windows.Media;
using WpfStudio.Runtime.Terminal;

namespace WpfStudio.App.Services;

/// <summary>A terminal in the colours of the theme. The sixteen names a program picks from are the theme's status and syntax colours.</summary>
public static class TerminalPalette
{
    public static TerminalColours For(Palette palette) => new()
    {
        Background = Hex(palette.Surface),
        Foreground = Hex(palette.Text),
        Cursor = Hex(palette.Accent),
        SelectionBackground = Hex(palette.Colors["EditorSelectionBrush"]),
        Black = palette.IsLight ? "#1C1D21" : "#32353D",
        Red = Hex(palette.Colors["DangerBrush"]),
        Green = Hex(palette.Colors["SuccessBrush"]),
        Yellow = Hex(palette.Colors["WarningBrush"]),
        Blue = palette.IsLight ? "#1F5FB8" : "#6FA8F5",
        Magenta = palette.IsLight ? "#8A3D9E" : "#CF93E4",
        Cyan = palette.IsLight ? "#0B7A8E" : "#56C2D0",
        White = palette.IsLight ? "#D5D8DE" : "#C8CBD3",
        BrightBlack = Hex(palette.Colors["SubtleBrush"]),
        BrightRed = palette.IsLight ? "#D9483F" : "#FF9A93",
        BrightGreen = palette.IsLight ? "#249A65" : "#83E0B4",
        BrightYellow = palette.IsLight ? "#A87200" : "#F4D07E",
        BrightBlue = palette.IsLight ? "#3B7DD8" : "#9CC7FF",
        BrightMagenta = palette.IsLight ? "#A652BC" : "#E3B9F1",
        BrightCyan = palette.IsLight ? "#1494AB" : "#8ADCE6",
        BrightWhite = "#FFFFFF"
    };

    private static string Hex(Color colour) => $"#{colour.R:X2}{colour.G:X2}{colour.B:X2}";
}
