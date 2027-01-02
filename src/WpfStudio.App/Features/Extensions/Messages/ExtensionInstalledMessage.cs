using WpfStudio.Extensions.Installed;

namespace WpfStudio.App.Features.Extensions.Messages;

/// <summary>
/// An extension that wasn't there before is installed and can start at once.
/// </summary>
public sealed record ExtensionInstalledMessage(InstalledExtension Extension);
