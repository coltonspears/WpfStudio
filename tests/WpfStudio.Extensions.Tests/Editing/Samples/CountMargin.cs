using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// The number of characters.
/// </summary>
internal sealed class CountMargin : TextBlock, IWpfTextViewMargin
{
    /// <summary>
    /// Its name.
    /// </summary>
    public const string MarginName = "Count";

    /// <summary>
    /// Counts.
    /// </summary>
    /// <param name="view">The editor.</param>
    public CountMargin(IWpfTextView view)
    {
        Height = 20;
        Text = view.TextSnapshot.Length.ToString(CultureInfo.InvariantCulture);
        view.TextBuffer.Changed += (_, e) => Text = e.After.Length.ToString(CultureInfo.InvariantCulture);
    }

    /// <inheritdoc/>
    public FrameworkElement VisualElement => this;

    /// <inheritdoc/>
    public double MarginSize => ActualHeight;

    /// <inheritdoc/>
    public bool Enabled => true;

    /// <inheritdoc/>
    public ITextViewMargin? GetTextViewMargin(string marginName) => marginName == MarginName ? this : null;

    /// <inheritdoc/>
    public void Dispose()
    {
    }
}
