using System.Globalization;
using System.Text;

namespace WpfStudio.Core.Files.QuickLook;

/// <summary>One row of the hex view: the offset, sixteen bytes in hex and the same bytes as ASCII.</summary>
public sealed record QuickLookHexRow(string Offset, string Hex, string Text);

/// <summary>Formats a window of bytes as hex rows.</summary>
public static class QuickLookHex
{
    public const int BytesPerRow = 16;
    /// <summary>The hex view shows the start of a file only, so a large file costs no more than a small one.</summary>
    public const int WindowLength = 64 * 1024;

    public static IReadOnlyList<QuickLookHexRow> Rows(ReadOnlySpan<byte> data, long startOffset = 0)
    {
        var rows = new QuickLookHexRow[(data.Length + BytesPerRow - 1) / BytesPerRow];
        var hex = new StringBuilder(BytesPerRow * 3 + 1);
        var text = new StringBuilder(BytesPerRow);
        for (var row = 0; row < rows.Length; row++)
        {
            hex.Clear(); text.Clear();
            var slice = data.Slice(row * BytesPerRow, Math.Min(BytesPerRow, data.Length - row * BytesPerRow));
            for (var i = 0; i < BytesPerRow; i++)
            {
                if (i > 0) hex.Append(i == BytesPerRow / 2 ? "  " : " ");
                if (i < slice.Length)
                {
                    hex.Append(slice[i].ToString("X2", CultureInfo.InvariantCulture));
                    text.Append(slice[i] is >= 0x20 and < 0x7F ? (char)slice[i] : '.');
                }
                // A short last row keeps the text column where the others have it.
                else hex.Append("  ");
            }
            rows[row] = new((startOffset + row * BytesPerRow).ToString("X8", CultureInfo.InvariantCulture), hex.ToString(), text.ToString());
        }
        return rows;
    }
}

/// <summary>Zoom levels of the image viewer: the steps the buttons and Ctrl+wheel move through, and fitting to the view.</summary>
public static class QuickLookZoom
{
    public const double Minimum = 0.02;
    public const double Maximum = 32;
    public static IReadOnlyList<double> Steps { get; } = [0.05, 0.1, 0.125, 0.25, 1 / 3d, 0.5, 2 / 3d, 0.75, 1, 1.5, 2, 3, 4, 6, 8, 12, 16, 24, 32];

    /// <summary>The next step above the current zoom, which may be between steps after fitting.</summary>
    public static double In(double zoom)
    {
        foreach (var step in Steps) if (step > zoom * 1.001) return step;
        return Maximum;
    }

    public static double Out(double zoom)
    {
        for (var i = Steps.Count - 1; i >= 0; i--) if (Steps[i] < zoom / 1.001) return Steps[i];
        return Math.Min(zoom, Steps[0]);
    }

    /// <summary>
    /// The zoom that shows the whole picture in the view, never above 100%: a small icon is shown at its real size, not
    /// blown up, until the user zooms in.
    /// </summary>
    public static double Fit(double pixelWidth, double pixelHeight, double viewWidth, double viewHeight)
    {
        if (pixelWidth <= 0 || pixelHeight <= 0 || viewWidth <= 0 || viewHeight <= 0) return 1;
        return Math.Clamp(Math.Min(Math.Min(viewWidth / pixelWidth, viewHeight / pixelHeight), 1), Minimum, 1);
    }

    public static string Percent(double zoom) => Math.Round(zoom * 100).ToString("0", CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// The width to decode a picture at so its long side is at most <paramref name="maximum"/> pixels; null when it already
    /// fits. Decoding wider than any screen only costs memory.
    /// </summary>
    public static int? ReducedDecodeWidth(int pixelWidth, int pixelHeight, int maximum = 8192)
    {
        if (pixelWidth <= maximum && pixelHeight <= maximum) return null;
        return pixelWidth >= pixelHeight ? maximum : Math.Max(1, (int)Math.Round((double)pixelWidth * maximum / pixelHeight));
    }
}

/// <summary>Sizes and lists in the words the viewer uses.</summary>
public static class QuickLookFormat
{
    public static string Size(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => (bytes / (1024d * 1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
        >= 1024 * 1024 => (bytes / (1024d * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
        >= 1024 => (bytes / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB",
        1 => "1 byte",
        _ => bytes.ToString(CultureInfo.InvariantCulture) + " bytes",
    };

    public static string Pixels(int width, int height) => width.ToString(CultureInfo.InvariantCulture) + " × " + height.ToString(CultureInfo.InvariantCulture);

    /// <summary>The colour of a pixel as <c>#RRGGBB</c>, or <c>#AARRGGBB</c> when it is not opaque, as XAML writes colours.</summary>
    public static string Color(byte alpha, byte red, byte green, byte blue) =>
        alpha == 255 ? $"#{red:X2}{green:X2}{blue:X2}" : $"#{alpha:X2}{red:X2}{green:X2}{blue:X2}";
}

/// <summary>
/// Orders file names as people read them: "icon2.png" before "icon10.png". Digits compare by value, everything else by
/// ordinal case-insensitive comparison, so the order does not depend on the machine's culture.
/// </summary>
public sealed class QuickLookNaturalComparer : IComparer<string?>
{
    public static QuickLookNaturalComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                int startX = i, startY = j;
                while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                var digitsX = x.AsSpan(startX, i - startX).TrimStart('0');
                var digitsY = y.AsSpan(startY, j - startY).TrimStart('0');
                if (digitsX.Length != digitsY.Length) return digitsX.Length.CompareTo(digitsY.Length);
                var byValue = digitsX.SequenceCompareTo(digitsY);
                if (byValue != 0) return byValue;
                // "01" and "1" have the same value; the shorter spelling first keeps the order total.
                var bySpelling = (i - startX).CompareTo(j - startY);
                if (bySpelling != 0) return bySpelling;
                continue;
            }
            var byChar = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
            if (byChar != 0) return byChar;
            i++; j++;
        }
        var byLength = (x.Length - i).CompareTo(y.Length - j);
        return byLength != 0 ? byLength : string.CompareOrdinal(x, y);
    }
}

/// <summary>The images next to one: what the arrow keys move between.</summary>
public static class QuickLookSiblings
{
    /// <summary>The images among <paramref name="files"/> in natural order.</summary>
    public static IReadOnlyList<string> Images(IEnumerable<string> files) =>
        [.. files.Where(QuickLookFileTypes.IsImage).OrderBy(Path.GetFileName, QuickLookNaturalComparer.Instance)];

    /// <summary>The image <paramref name="step"/> places from <paramref name="current"/>; null past either end.</summary>
    public static string? Neighbour(IReadOnlyList<string> images, string current, int step)
    {
        var index = -1;
        for (var i = 0; i < images.Count; i++) if (string.Equals(images[i], current, StringComparison.OrdinalIgnoreCase)) { index = i; break; }
        if (index < 0) return null;
        var next = index + step;
        return next >= 0 && next < images.Count ? images[next] : null;
    }

    /// <summary>"3 of 12", or empty for a lone image.</summary>
    public static string Position(IReadOnlyList<string> images, string current)
    {
        if (images.Count < 2) return "";
        for (var i = 0; i < images.Count; i++)
            if (string.Equals(images[i], current, StringComparison.OrdinalIgnoreCase))
                return (i + 1).ToString(CultureInfo.InvariantCulture) + " of " + images.Count.ToString(CultureInfo.InvariantCulture);
        return "";
    }
}
