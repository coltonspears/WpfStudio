using System.Runtime.InteropServices;

namespace WpfStudio.Extensions.Host.Settings.Unified;

/// <summary>
/// The name under which extensions ask for <see cref="UnifiedSettingsManager"/>. They declare a type of their own for it, so only its id counts.
/// </summary>
[Guid("E3684F31-344E-42EA-9047-B620FDC7AC25")]
internal interface IUnifiedSettingsKey;
