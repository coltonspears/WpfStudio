using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Sessions;

/// <summary>
/// An editor is ready for extensions.
/// </summary>
/// <param name="View">The editor.</param>
internal sealed record ViewOpenedMessage(EditorView View);
