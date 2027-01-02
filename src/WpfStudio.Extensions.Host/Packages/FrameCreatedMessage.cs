using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Sent when a window of an extension gets its frame.
/// </summary>
/// <param name="Frame">The frame.</param>
internal sealed record FrameCreatedMessage(IVsWindowFrame Frame);
