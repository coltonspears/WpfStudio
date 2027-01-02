using System.Windows.Input;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// A command below the table about a declaration.
/// </summary>
/// <param name="Title">What it says.</param>
/// <param name="Command">What it does.</param>
public sealed record LensLink(string Title, ICommand Command);
