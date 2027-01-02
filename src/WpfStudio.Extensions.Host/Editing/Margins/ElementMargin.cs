using System.Windows;
using Microsoft.VisualStudio.Text.Editor;

namespace WpfStudio.Extensions.Host.Editing.Margins;

/// <summary>
/// A margin made of an element.
/// </summary>
/// <param name="name">Its name.</param>
/// <param name="element">The element.</param>
/// <param name="owner">What is to be disposed of with the margin.</param>
internal sealed class ElementMargin(string name, FrameworkElement element, IDisposable owner) : IWpfTextViewMargin
{
    /// <summary>
    /// Its name.
    /// </summary>
    public string Name => name;

    /// <inheritdoc/>
    public FrameworkElement VisualElement => element;

    /// <inheritdoc/>
    public double MarginSize => element.ActualHeight;

    /// <inheritdoc/>
    public bool Enabled => true;

    /// <inheritdoc/>
    public ITextViewMargin? GetTextViewMargin(string marginName) => marginName == name ? this : null;

    /// <inheritdoc/>
    public void Dispose() => owner.Dispose();
}
