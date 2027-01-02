using Microsoft.VisualStudio.TextManager.Interop;
using WpfStudio.Extensions.Host.Editing.Adapters;

namespace WpfStudio.Extensions.Host.Editing.Sessions;

/// <summary>
/// An editor and its text in the older form.
/// </summary>
/// <param name="View">The editor.</param>
/// <param name="Lines">The text.</param>
internal sealed record OlderForm(TextViewAdapter View, IVsTextLines Lines);
