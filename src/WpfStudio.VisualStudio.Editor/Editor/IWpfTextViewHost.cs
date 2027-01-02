using System;
using System.Windows.Controls;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// An editor together with its margins.
/// </summary>
public interface IWpfTextViewHost
{
    /// <summary>
    /// The host is closed.
    /// </summary>
    bool IsClosed { get; }

    /// <summary>
    /// The editor.
    /// </summary>
    IWpfTextView TextView { get; }

    /// <summary>
    /// The control that holds the editor and its margins.
    /// </summary>
    Control HostControl { get; }

    /// <summary>
    /// The host has closed.
    /// </summary>
    event EventHandler Closed;

    /// <summary>
    /// Closes the editor.
    /// </summary>
    void Close();

    /// <summary>
    /// A margin by its name.
    /// </summary>
    IWpfTextViewMargin GetTextViewMargin(string marginName);
}
