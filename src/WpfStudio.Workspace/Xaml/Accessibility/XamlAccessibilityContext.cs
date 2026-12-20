using Microsoft.CodeAnalysis;
using WpfStudio.Core;
using WpfStudio.Core.Accessibility;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// What the accessibility rules may know beyond the markup, for one analysis: the settings, and when the project is loaded its
/// compilation (which control a custom element derives from) and its resources (the colours behind a brush key). Both are
/// optional: without them the rules judge only what the markup says, and stay silent where that is not enough.
/// </summary>
internal sealed class XamlAccessibilityContext(XamlAccessibilitySettings settings, Compilation? compilation = null, XamlResourceContext? resources = null,
    CancellationToken token = default)
{
    public XamlAccessibilitySettings Settings => settings;
    public XamlResourceContext? Resources => resources;
    public Compilation? Compilation => compilation;
    public CancellationToken Token => token;

    /// <summary>Built on first use: most documents name no custom control and no colour resource.</summary>
    public SchemaTypeResolver? Types => compilation is null ? null : field ??= new(compilation, token);

    public XamlResourceGraph? Graph => compilation is null ? null : field ??= new(compilation, resources, token);
}

/// <summary>
/// The settings as the worker sees them. The editor writes them to a file in the data folder; this reads it again only when
/// it has changed, which costs one file-time check per analysis.
/// </summary>
internal static class XamlAccessibilityOptions
{
    private static readonly Lock Gate = new();
    private static (string Path, DateTime Written, XamlAccessibilitySettings Settings)? _cache;

    /// <summary>Tests point this at their own file; null means the data folder's.</summary>
    internal static string? PathOverride { get; set; }

    public static string SettingsPath => PathOverride ?? XamlAccessibilitySettings.PathIn(AppPaths.DataDirectory);

    public static XamlAccessibilitySettings Current
    {
        get
        {
            var path = SettingsPath;
            DateTime written;
            try
            {
                written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                written = DateTime.MinValue;
            }
            lock (Gate)
            {
                if (_cache is { } cached && cached.Path == path && cached.Written == written) return cached.Settings;
                var settings = written == DateTime.MinValue ? new XamlAccessibilitySettings() : XamlAccessibilitySettings.Load(path);
                _cache = (path, written, settings);
                return settings;
            }
        }
    }
}
