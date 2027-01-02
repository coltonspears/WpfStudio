using WpfStudio.Extensions.Installed;
using WpfStudio.Extensions.Packages;

namespace WpfStudio.App.Features.Extensions.Messages;

/// <summary>
/// The user should see the other extensions that an installed one brings together or needs.
/// </summary>
/// <param name="Extension">The installed extension.</param>
/// <param name="Companions">The others.</param>
public sealed record ShowCompanionsMessage(InstalledExtension Extension, IReadOnlyList<Companion> Companions);
