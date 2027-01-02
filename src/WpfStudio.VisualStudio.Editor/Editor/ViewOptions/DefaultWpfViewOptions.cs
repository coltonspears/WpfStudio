using System.Windows.Input;

namespace Microsoft.VisualStudio.Text.Editor;

/// <summary>
/// The settings of an editor that only matter where it is drawn. The published code of the editor keeps most of them in
/// <see cref="DefaultTextViewOptions"/>, while extensions ask for them here.
/// </summary>
public static class DefaultWpfViewOptions
{
    /// <summary>
    /// The name of <see cref="EnableHighlightCurrentLineId"/>.
    /// </summary>
    public const string EnableHighlightCurrentLineName = DefaultTextViewOptions.EnableHighlightCurrentLineName;

    /// <summary>
    /// The name of <see cref="EnableSimpleGraphicsId"/>.
    /// </summary>
    public const string EnableSimpleGraphicsName = DefaultTextViewOptions.EnableSimpleGraphicsName;

    /// <summary>
    /// The name of <see cref="EnableMouseWheelZoomId"/>.
    /// </summary>
    public const string EnableMouseWheelZoomName = DefaultTextViewOptions.EnableMouseWheelZoomName;

    /// <summary>
    /// The name of <see cref="AppearanceCategory"/>.
    /// </summary>
    public const string AppearanceCategoryName = DefaultTextViewOptions.AppearanceCategoryName;

    /// <summary>
    /// The name of <see cref="ZoomLevelId"/>.
    /// </summary>
    public const string ZoomLevelName = DefaultTextViewOptions.ZoomLevelName;

    /// <summary>
    /// The name of <see cref="ClickGoToDefEnabledId"/>.
    /// </summary>
    public const string ClickGoToDefEnabledName = DefaultTextViewOptions.ClickGoToDefEnabledName;

    /// <summary>
    /// The name of <see cref="ClickGoToDefOpensPeekId"/>.
    /// </summary>
    public const string ClickGoToDefOpensPeekName = DefaultTextViewOptions.ClickGoToDefOpensPeekName;

    /// <summary>
    /// The name of <see cref="UseReducedOpacityForHighContrastOptionId"/>.
    /// </summary>
    public const string UseReducedOpacityForHighContrastOptionName = DefaultTextViewOptions.UseReducedOpacityForHighContrastOptionName;

    /// <summary>
    /// The name of <see cref="ClickGoToDefModifierKeyId"/>.
    /// </summary>
    public const string ClickGoToDefModifierKeyName = "TextView/ClickGoToDefModifierKey";

    /// <summary>
    /// Whether the line with the caret stands out.
    /// </summary>
    public static readonly EditorOptionKey<bool> EnableHighlightCurrentLineId = DefaultTextViewOptions.EnableHighlightCurrentLineId;

    /// <summary>
    /// Whether the editor is drawn without gradients.
    /// </summary>
    public static readonly EditorOptionKey<bool> EnableSimpleGraphicsId = DefaultTextViewOptions.EnableSimpleGraphicsId;

    /// <summary>
    /// Whether the wheel of the mouse makes the text larger.
    /// </summary>
    public static readonly EditorOptionKey<bool> EnableMouseWheelZoomId = DefaultTextViewOptions.EnableMouseWheelZoomId;

    /// <summary>
    /// Which set of fonts and colors the editor has.
    /// </summary>
    public static readonly EditorOptionKey<string> AppearanceCategory = DefaultTextViewOptions.AppearanceCategory;

    /// <summary>
    /// How large the text is, in percent.
    /// </summary>
    public static readonly EditorOptionKey<double> ZoomLevelId = DefaultTextViewOptions.ZoomLevelId;

    /// <summary>
    /// Whether a click with a key held down goes to a definition.
    /// </summary>
    public static readonly EditorOptionKey<bool> ClickGoToDefEnabledId = DefaultTextViewOptions.ClickGoToDefEnabledId;

    /// <summary>
    /// Whether such a click shows the definition in place.
    /// </summary>
    public static readonly EditorOptionKey<bool> ClickGoToDefOpensPeekId = DefaultTextViewOptions.ClickGoToDefOpensPeekId;

    /// <summary>
    /// Whether marks are less opaque in high contrast.
    /// </summary>
    public static readonly EditorOptionKey<bool> UseReducedOpacityForHighContrastOptionId = DefaultTextViewOptions.UseReducedOpacityForHighContrastOptionId;

    /// <summary>
    /// The key that makes a click go to a definition.
    /// </summary>
    public static readonly EditorOptionKey<ModifierKeys> ClickGoToDefModifierKeyId = new(ClickGoToDefModifierKeyName);
}
