using Microsoft.VisualStudio.Shell;

namespace Microsoft.VisualStudio.PlatformUI;

/// <summary>
/// The colours of progress bars.
/// </summary>
public static class ProgressBarColors
{
    // WpfStudio's own id. The documentation doesn't show Visual Studio's.
    public static readonly Guid Category = new("5b0a4d3e-6a0c-4d5f-9a55-1f2f0d6c2a05");

    public static ThemeResourceKey BackgroundBrushKey { get; } = new(Category, "ProgressBarBackground", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey BackgroundColorKey { get; } = new(Category, "ProgressBarBackground", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey IndicatorFillBrushKey { get; } = new(Category, "ProgressBarIndicatorFill", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey IndicatorFillColorKey { get; } = new(Category, "ProgressBarIndicatorFill", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey IndicatorFillCriticalBrushKey { get; } = new(Category, "ProgressBarIndicatorFillCritical", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey IndicatorFillCriticalColorKey { get; } = new(Category, "ProgressBarIndicatorFillCritical", ThemeResourceKeyType.BackgroundColor);
    public static ThemeResourceKey IndicatorFillWarningBrushKey { get; } = new(Category, "ProgressBarIndicatorFillWarning", ThemeResourceKeyType.BackgroundBrush);
    public static ThemeResourceKey IndicatorFillWarningColorKey { get; } = new(Category, "ProgressBarIndicatorFillWarning", ThemeResourceKeyType.BackgroundColor);
}
