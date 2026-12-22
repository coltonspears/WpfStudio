using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;
using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost;

/// <summary>
/// What one render's variant changed in the host (WPF › Preview variants…), so that it can be put back: the rendering thread's
/// cultures, set before anything is loaded, and the application resources a theme replaced, set once the application's own
/// are in place and before the view is created. The cultures go back when the render ends; the resources when its preview
/// is cleared, so a view stays as it was drawn while it is shown. Dispatcher-owned.
/// </summary>
internal sealed class PreviewVariantScope
{
    private static readonly XNamespace XamlLanguage = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private readonly PreviewVariantSettings _settings;
    private readonly CultureInfo _previousCulture, _previousUICulture;
    private bool _cultureRestored;
    private ResourceDictionary? _applicationResources, _combined;

    private PreviewVariantScope(PreviewVariantSettings settings, CultureInfo? culture)
    {
        _settings = settings;
        Culture = culture;
        _previousCulture = CultureInfo.CurrentCulture;
        _previousUICulture = CultureInfo.CurrentUICulture;
        if (culture is null) return;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }

    public CultureInfo? Culture { get; }
    public double Scale => _settings.Scale;

    /// <summary>Checks the variant and sets the cultures. Null without a variant. A setting the host cannot use fails the render with what to change.</summary>
    public static PreviewVariantScope? Enter(PreviewVariantSettings? settings)
    {
        if (settings is null) return null;
        if (!double.IsFinite(settings.Scale) || settings.Scale < 1 || settings.Scale > 4)
            throw new ArgumentException("The preview scale must be between 100% and 400%.");
        if (settings.ThemeText is { Length: > 2_000_000 }) throw new ArgumentException("The theme dictionary is too large to preview. Choose a smaller one.");
        return new(settings, FindCulture(settings.Culture));
    }

    private static CultureInfo? FindCulture(string? name)
    {
        string trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0) return null;
        try
        {
#if NETFRAMEWORK
            return CultureInfo.GetCultureInfo(trimmed);
#else
            return CultureInfo.GetCultureInfo(trimmed, predefinedOnly: true);
#endif
        }
        catch (CultureNotFoundException)
        {
            throw new ArgumentException($"Windows does not know the culture '{name}'. Choose another culture.");
        }
    }

    /// <summary>
    /// Gives a source view's root the variant's language in its markup, unless the view names one itself. A binding reads its
    /// element's language once, when it first formats a value, which can be while the markup is still being read.
    /// </summary>
    public static void MarkLanguage(XElement root, PreviewVariantSettings? settings, Type? rootType)
    {
        if (settings?.Culture is not { Length: > 0 } name || rootType is null
            || !typeof(FrameworkElement).IsAssignableFrom(rootType) && !typeof(FrameworkContentElement).IsAssignableFrom(rootType)
            || root.Attribute(XNamespace.Xml + "lang") is not null || root.Attribute("Language") is not null) return;
        try
        {
            root.SetAttributeValue(XNamespace.Xml + "lang", CultureInfo.GetCultureInfo(name.Trim()).IetfLanguageTag);
        }
        catch (CultureNotFoundException) { }
    }

    /// <summary>
    /// Replaces the application's resources with a dictionary that merges them and then the theme, so the theme's keys win over
    /// theirs for this render. Called once the application's resources for the render are loaded, before the view is created.
    /// </summary>
    public void ApplyResources(Assembly? assembly)
    {
        if (_settings.ThemeText is null && !_settings.HighContrast) return;
        RestoreResources();
        var application = Application.Current ?? throw new InvalidOperationException("The preview host application is unavailable.");
        var combined = new ResourceDictionary();
        var original = application.Resources;
        combined.MergedDictionaries.Add(original);
        if (_settings.ThemeText is { } text) combined.MergedDictionaries.Add(LoadTheme(_settings.ThemePath, text, assembly));
        if (_settings.HighContrast) combined.MergedDictionaries.Add(HighContrastColours());
        application.Resources = combined;
        _applicationResources = original;
        _combined = combined;
    }

    /// <summary>Puts the root's language and flow direction to the variant's, leaving any the view sets itself unless a direction was chosen outright.</summary>
    public void ApplyToRoot(FrameworkElement root)
    {
        if (Culture is { } culture && root.ReadLocalValue(FrameworkElement.LanguageProperty) == DependencyProperty.UnsetValue)
            root.Language = XmlLanguage.GetLanguage(culture.IetfLanguageTag);
        switch (_settings.Flow)
        {
            case PreviewVariantFlow.LeftToRight:
                root.FlowDirection = FlowDirection.LeftToRight;
                break;
            case PreviewVariantFlow.RightToLeft:
                root.FlowDirection = FlowDirection.RightToLeft;
                break;
            default:
                if (Culture is { } reading && root.ReadLocalValue(FrameworkElement.FlowDirectionProperty) == DependencyProperty.UnsetValue)
                    root.FlowDirection = reading.TextInfo.IsRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
                break;
        }
    }

    /// <summary>The cultures the thread had before the render. Safe to call more than once.</summary>
    public void RestoreCulture()
    {
        if (_cultureRestored) return;
        _cultureRestored = true;
        if (Culture is null) return;
        CultureInfo.CurrentCulture = _previousCulture;
        CultureInfo.CurrentUICulture = _previousUICulture;
    }

    /// <summary>The application's own resources again, unless something else has replaced them since. Safe to call more than once.</summary>
    public void RestoreResources()
    {
        var combined = _combined;
        var original = _applicationResources;
        _combined = null;
        _applicationResources = null;
        if (combined is null || original is null) return;
        // The original must leave the merged list before it can be the application's resources again.
        combined.MergedDictionaries.Clear();
        if (Application.Current is { } application && ReferenceEquals(application.Resources, combined)) application.Resources = original;
    }

    public void Restore()
    {
        RestoreCulture();
        RestoreResources();
    }

    /// <summary>
    /// Reads the theme as loose XAML, as the view itself is read: what only compiled XAML may contain is left out, and the
    /// project's own namespaces name its assembly. Other dictionaries it merges by a relative Source are found beside it.
    /// </summary>
    private static ResourceDictionary LoadTheme(string? path, string text, Assembly? assembly)
    {
        string name = string.IsNullOrWhiteSpace(path) ? "The theme dictionary" : Path.GetFileName(path);
        try
        {
            string baseUri = path is not null && Path.IsPathFullyQualified(path) ? new Uri(Path.GetFullPath(path), UriKind.Absolute).AbsoluteUri : "";
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2_000_000 }, baseUri);
            var document = XDocument.Load(reader, LoadOptions.SetBaseUri | LoadOptions.SetLineInfo);
            var root = document.Root ?? throw new InvalidOperationException("it has no root element.");
            if (root.Name != Presentation + "ResourceDictionary") throw new InvalidOperationException("its root is not a ResourceDictionary.");
            foreach (var element in root.DescendantsAndSelf().ToArray())
            {
                foreach (var attribute in element.Attributes().Where(attribute => attribute.Name.Namespace == XamlLanguage
                    && attribute.Name.LocalName is "Class" or "ClassModifier" or "Subclass" or "FieldModifier").ToArray())
                    attribute.Remove();
                // An event setter needs the code-behind a loose dictionary does not have.
                if (element.Name == Presentation + "EventSetter")
                {
                    element.Remove();
                    continue;
                }
                if (element.Name.LocalName == "ResourceDictionary" && element.Attribute("Source") is { } source)
                {
                    // As for the view: an assembly-qualified dictionary belongs to the pack scheme, not to a drive-rooted file path.
                    string uri = source.Value;
                    int component = uri.IndexOf(";component/", StringComparison.OrdinalIgnoreCase);
                    if (uri.StartsWith('/') && component > 1 && uri.IndexOf('/', 1, component - 1) < 0)
                        source.Value = "pack://application:,,," + uri;
                }
            }
            if (assembly is not null) PreviewDocument.QualifyProjectNamespaces(root, assembly);
            using var markup = document.CreateReader();
            return XamlReader.Load(markup) as ResourceDictionary ?? throw new InvalidOperationException("it did not load as a ResourceDictionary.");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Not chained: a failed render reports its innermost exception, and this message is the one that names the theme.
            throw new InvalidOperationException($"{name} could not be used as the theme: {exception.GetBaseException().Message}");
        }
    }

    /// <summary>
    /// The Windows "High Contrast Black" colours on the system colour keys. Only resources that look those keys up change; the
    /// standard control templates keep their own colours, as they do not in Windows' real high contrast mode.
    /// </summary>
    private static ResourceDictionary HighContrastColours()
    {
        var colours = new ResourceDictionary();
        void Put(ResourceKey brushKey, ResourceKey? colourKey, uint argb)
        {
            var colour = Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
            var brush = new SolidColorBrush(colour);
            brush.Freeze();
            colours[brushKey] = brush;
            if (colourKey is not null) colours[colourKey] = colour;
        }
        const uint black = 0xFF000000, white = 0xFFFFFFFF, cyan = 0xFF1AEBFF, green = 0xFF3FF23F, yellow = 0xFFFFFF00, gray = 0xFF808080;
        Put(SystemColors.WindowBrushKey, SystemColors.WindowColorKey, black);
        Put(SystemColors.WindowTextBrushKey, SystemColors.WindowTextColorKey, white);
        Put(SystemColors.WindowFrameBrushKey, SystemColors.WindowFrameColorKey, white);
        Put(SystemColors.ControlBrushKey, SystemColors.ControlColorKey, black);
        Put(SystemColors.ControlTextBrushKey, SystemColors.ControlTextColorKey, white);
        Put(SystemColors.ControlLightBrushKey, SystemColors.ControlLightColorKey, white);
        Put(SystemColors.ControlLightLightBrushKey, SystemColors.ControlLightLightColorKey, white);
        Put(SystemColors.ControlDarkBrushKey, SystemColors.ControlDarkColorKey, white);
        Put(SystemColors.ControlDarkDarkBrushKey, SystemColors.ControlDarkDarkColorKey, white);
        Put(SystemColors.HighlightBrushKey, SystemColors.HighlightColorKey, cyan);
        Put(SystemColors.HighlightTextBrushKey, SystemColors.HighlightTextColorKey, black);
        Put(SystemColors.InactiveSelectionHighlightBrushKey, null, cyan);
        Put(SystemColors.InactiveSelectionHighlightTextBrushKey, null, black);
        Put(SystemColors.HotTrackBrushKey, SystemColors.HotTrackColorKey, yellow);
        Put(SystemColors.GrayTextBrushKey, SystemColors.GrayTextColorKey, green);
        Put(SystemColors.MenuBrushKey, SystemColors.MenuColorKey, black);
        Put(SystemColors.MenuBarBrushKey, SystemColors.MenuBarColorKey, black);
        Put(SystemColors.MenuTextBrushKey, SystemColors.MenuTextColorKey, white);
        Put(SystemColors.MenuHighlightBrushKey, SystemColors.MenuHighlightColorKey, cyan);
        Put(SystemColors.InfoBrushKey, SystemColors.InfoColorKey, black);
        Put(SystemColors.InfoTextBrushKey, SystemColors.InfoTextColorKey, white);
        Put(SystemColors.ActiveBorderBrushKey, SystemColors.ActiveBorderColorKey, white);
        Put(SystemColors.InactiveBorderBrushKey, SystemColors.InactiveBorderColorKey, gray);
        Put(SystemColors.ActiveCaptionBrushKey, SystemColors.ActiveCaptionColorKey, black);
        Put(SystemColors.ActiveCaptionTextBrushKey, SystemColors.ActiveCaptionTextColorKey, white);
        Put(SystemColors.InactiveCaptionBrushKey, SystemColors.InactiveCaptionColorKey, black);
        Put(SystemColors.InactiveCaptionTextBrushKey, SystemColors.InactiveCaptionTextColorKey, green);
        Put(SystemColors.GradientActiveCaptionBrushKey, SystemColors.GradientActiveCaptionColorKey, black);
        Put(SystemColors.GradientInactiveCaptionBrushKey, SystemColors.GradientInactiveCaptionColorKey, black);
        Put(SystemColors.AppWorkspaceBrushKey, SystemColors.AppWorkspaceColorKey, black);
        Put(SystemColors.DesktopBrushKey, SystemColors.DesktopColorKey, black);
        Put(SystemColors.ScrollBarBrushKey, SystemColors.ScrollBarColorKey, black);
        return colours;
    }
}
