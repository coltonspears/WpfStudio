using Microsoft.VisualStudio.Extensibility.Editor;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// Something that an extension adds to editors.
/// </summary>
/// <param name="Part">The extension's object.</param>
/// <param name="Work">Calls the extension.</param>
internal sealed record EditorGuest(ITextViewExtension Part, SerialWork Work);
