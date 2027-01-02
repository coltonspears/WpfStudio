namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A piece of text in a message bar.
/// </summary>
public interface IVsInfoBarTextSpan
{
    string Text { get; }

    bool Bold { get; }

    bool Italic { get; }

    bool Underline { get; }
}
