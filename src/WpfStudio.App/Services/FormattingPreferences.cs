using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Formatting;

namespace WpfStudio.App.Services;

/// <summary>
/// Format on save and the code cleanup profile, as the settings page edits them. Part of <see cref="EditorPreferences"/>,
/// which saves it with the other editor settings.
/// </summary>
public sealed partial class FormattingPreferences : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FormatsOnSave))]
    public partial FormatOnSaveMode FormatOnSave { get; set; }

    [ObservableProperty]
    public partial bool FormatCSharpOnSave { get; set; } = true;

    [ObservableProperty]
    public partial bool FormatXamlOnSave { get; set; } = true;

    [ObservableProperty]
    public partial bool CleanupOnSave { get; set; }

    [ObservableProperty]
    public partial bool CleanupFormat { get; set; } = true;

    [ObservableProperty]
    public partial bool CleanupSortUsings { get; set; } = true;

    [ObservableProperty]
    public partial bool CleanupRemoveUnusedUsings { get; set; } = true;

    [ObservableProperty]
    public partial bool CleanupApplyCodeStyle { get; set; } = true;

    [ObservableProperty]
    public partial bool CleanupTrimTrailingWhitespace { get; set; } = true;

    [ObservableProperty]
    public partial bool CleanupFinalNewline { get; set; } = true;

    public bool FormatsOnSave => FormatOnSave != FormatOnSaveMode.Off;

    /// <summary>The choices of the format on save dropdown, in the order shown.</summary>
    public static IReadOnlyList<FormatOnSaveChoice> FormatOnSaveChoices { get; } =
    [
        new(FormatOnSaveMode.Off, "Off", "Saving writes the text as it is."),
        new(FormatOnSaveMode.WholeFile, "Format the whole file", "Every line is formatted before the file is written."),
        new(FormatOnSaveMode.ChangedLines, "Format only the lines I changed", "Lines that differ from the text last saved or loaded are formatted; the rest stay byte for byte as they were, so diffs of old code stay small."),
    ];

    public void Load(FormattingSettings settings)
    {
        FormatOnSave = Enum.IsDefined(settings.FormatOnSave) ? settings.FormatOnSave : FormatOnSaveMode.Off;
        FormatCSharpOnSave = settings.FormatCSharpOnSave;
        FormatXamlOnSave = settings.FormatXamlOnSave;
        CleanupOnSave = settings.CleanupOnSave;
        CleanupFormat = settings.CleanupFormat;
        CleanupSortUsings = settings.CleanupSortUsings;
        CleanupRemoveUnusedUsings = settings.CleanupRemoveUnusedUsings;
        CleanupApplyCodeStyle = settings.CleanupApplyCodeStyle;
        CleanupTrimTrailingWhitespace = settings.CleanupTrimTrailingWhitespace;
        CleanupFinalNewline = settings.CleanupFinalNewline;
    }

    public FormattingSettings ToSettings() => new()
    {
        FormatOnSave = FormatOnSave, FormatCSharpOnSave = FormatCSharpOnSave, FormatXamlOnSave = FormatXamlOnSave, CleanupOnSave = CleanupOnSave,
        CleanupFormat = CleanupFormat, CleanupSortUsings = CleanupSortUsings, CleanupRemoveUnusedUsings = CleanupRemoveUnusedUsings,
        CleanupApplyCodeStyle = CleanupApplyCodeStyle, CleanupTrimTrailingWhitespace = CleanupTrimTrailingWhitespace, CleanupFinalNewline = CleanupFinalNewline,
    };
}

/// <summary>One entry of the format on save dropdown.</summary>
public sealed record FormatOnSaveChoice(FormatOnSaveMode Mode, string Label, string Description);
