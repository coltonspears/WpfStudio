using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// A piece of text in a message bar.
/// </summary>
public class InfoBarTextSpan : IVsInfoBarTextSpan
{
    public InfoBarTextSpan(string text, bool bold = false, bool italic = false, bool underline = false)
    {
        Text = text;
        Bold = bold;
        Italic = italic;
        Underline = underline;
    }

    public string Text { get; }

    public bool Bold { get; }

    public bool Italic { get; }

    public bool Underline { get; }
}
