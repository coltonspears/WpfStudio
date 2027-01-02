using System.ComponentModel.Composition;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Host.Editing.Languages.Popups;

/// <summary>
/// Gives each editor what passes its keys to open lists.
/// </summary>
[Export(typeof(IKeyProcessorProvider))]
[Name("WpfStudio session keys")]
[ContentType("any")]
[TextViewRole(PredefinedTextViewRoles.Interactive)]
internal sealed class SessionKeysProvider : IKeyProcessorProvider
{
    /// <summary>
    /// The lists that are open in each editor.
    /// </summary>
    [Import]
    public required IIntellisenseSessionStackMapService Stacks { get; init; }

    /// <inheritdoc/>
    public KeyProcessor GetAssociatedProcessor(IWpfTextView wpfTextView) => new SessionKeys(Stacks.GetStackForTextView(wpfTextView));
}
