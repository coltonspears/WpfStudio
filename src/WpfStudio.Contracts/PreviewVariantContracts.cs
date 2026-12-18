namespace WpfStudio.Contracts;

/// <summary>Which way a variant lays out its view: as its culture reads, or one direction whatever the culture.</summary>
public enum PreviewVariantFlow { FromCulture, LeftToRight, RightToLeft }

/// <summary>
/// One setting to render a view in other than the one it was designed in, so that the same text can be seen in several
/// side by side. The host applies it before the view is created and puts back what it changed afterwards; a request
/// without one renders as before.
/// <paramref name="Culture"/> becomes the rendering thread's culture and UI culture, so that strings from .resx files and
/// formats follow it, and the root's language; null keeps the host's own.
/// <paramref name="Flow"/> sets the root's flow direction: from the culture only when the view sets none itself.
/// <paramref name="ThemeText"/>, the text of the resource dictionary at <paramref name="ThemePath"/>, is merged after the
/// application's resources for this render only. <paramref name="HighContrast"/> also puts the Windows high contrast
/// colours on the system colour keys, which only resources that look those keys up follow.
/// <paramref name="Scale"/> is the render's device pixels per device-independent pixel: 1.5 draws the view as a user at
/// 150% scaling sees it, in a picture one and a half times as wide and as high.
/// </summary>
public sealed record PreviewVariantSettings(string? Culture = null, PreviewVariantFlow Flow = PreviewVariantFlow.FromCulture,
    string? ThemePath = null, string? ThemeText = null, bool HighContrast = false, double Scale = 1);
