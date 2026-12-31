using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.EditorFonts;
using WpfStudio.Core;
using WpfStudio.Core.ChoiceInputs;

namespace WpfStudio.App.Services;

/// <summary>
/// Editor settings every code editor follows live: font, indentation, what is drawn and how text behaves. One
/// instance, from the container, is shared by the settings page and all editors; <see cref="Load"/> and
/// <see cref="ToSettings"/> map it to the saved settings file.
/// </summary>
public sealed partial class EditorPreferences : ObservableObject
{
    public const double MinimumFontSize = 8, MaximumFontSize = 32;
    private const int RegularWeight = 400;
    private const int BoldWeight = 700;

    public EditorPreferences(FontCatalog fonts, SpellChecker? spelling = null)
    {
        Fonts = fonts;
        Spelling = spelling;
        EditorLineFont = EditorFont;
        // The installed families fill in from a background thread the first time the settings page reads them.
        fonts.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != nameof(FontCatalog.Families)) return;
            OnPropertyChanged(nameof(FontFamilyChoices)); OnPropertyChanged(nameof(FontFamilyNote));
            OnPropertyChanged(nameof(FontWeightChoices));
        };
    }

    /// <summary>The families the settings page offers.</summary>
    public FontCatalog Fonts { get; }
    /// <summary>What checks the words of a file while <see cref="CheckSpelling"/> is on.</summary>
    public SpellChecker? Spelling { get; }

    /// <summary>The family the settings file held when it was read, which the list keeps even if it is no longer installed.</summary>
    private string _savedFontFamily = EditorSettings.DefaultFontFamily;

    /// <summary>
    /// The font the text is drawn in, or a list of fonts of which the first installed one is.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorFont))]
    [NotifyPropertyChangedFor(nameof(FontFamilyNote))]
    [NotifyPropertyChangedFor(nameof(FontWeightChoices))]
    [NotifyPropertyChangedFor(nameof(HasLigatures))]
    public partial string FontFamily { get; set; } = EditorSettings.DefaultFontFamily;

    /// <summary>
    /// The installed fonts, fixed-width first, with the saved font (or list of fonts) first when it is not one of them.
    /// </summary>
    public IReadOnlyList<FontChoice> FontFamilyChoices
    {
        get
        {
            var saved = new FontChoice(_savedFontFamily, FontWidth.Unknown, []);

            return Fonts.Choices.Contains(saved) ? Fonts.Choices : [saved, .. Fonts.Choices];
        }
    }

    /// <summary>
    /// What the editor draws with when the font chosen first is not installed, or that the characters of the font do not line up. Empty
    /// when there is nothing to say, or before the list is read.
    /// </summary>
    public string FontFamilyNote =>
        ChoiceInputFonts.MissingNote(FontFamily, Fonts.Names, "Consolas") ?? ProportionalNote();

    /// <summary>
    /// How heavy the text is, as an OpenType weight: 400 is regular and 700 bold.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorFontWeight))]
    public partial int FontWeight { get; set; } = RegularWeight;

    /// <summary>
    /// The weights the chosen font has. The weight in use is always one of them: it is kept while other fonts are tried, and a font
    /// without it is drawn in the nearest one it has.
    /// </summary>
    public IReadOnlyList<FontWeightChoice> FontWeightChoices =>
    [
        .. (Fonts.Find(FontFamily)?.Weights ?? [RegularWeight, BoldWeight])
            .Append(FontWeight)
            .Distinct()
            .Order()
            .Select(weight => new FontWeightChoice(weight)),
    ];

    /// <summary>
    /// Characters that the font can draw as one, such as =&gt;, are drawn so.
    /// </summary>
    [ObservableProperty]
    public partial bool ShouldDrawLigatures { get; set; } = true;

    /// <summary>
    /// The chosen font has ligatures to turn on or off.
    /// </summary>
    public bool HasLigatures => LigatureDetector.HasLigatures(EditorFont);

    /// <summary>
    /// The height of a line in percent of what the font asks for.
    /// </summary>
    [ObservableProperty]
    public partial int LineSpacingPercent { get; set; } = LineSpacedFont.Unchanged;

    /// <summary>
    /// The /// comments above C# declarations are not shown until one is asked for.
    /// </summary>
    [ObservableProperty]
    public partial bool ShouldHideDocumentation { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(QuotedFontSize))] public partial double FontSize { get; set; } = 13;
    /// <summary>Editor text quoted in a popup, a step smaller than the editor itself.</summary>
    public double QuotedFontSize => Math.Max(MinimumFontSize, FontSize - 1);
    [ObservableProperty] public partial int TabSize { get; set; } = 4;
    [ObservableProperty] public partial bool InsertSpaces { get; set; } = true;
    [ObservableProperty] public partial bool ShowLineNumbers { get; set; } = true;
    [ObservableProperty] public partial bool HighlightCurrentLine { get; set; } = true;
    [ObservableProperty] public partial bool WordWrap { get; set; }
    [ObservableProperty] public partial bool ShowWhitespace { get; set; }
    [ObservableProperty] public partial bool ShowLineEndings { get; set; }
    [ObservableProperty] public partial bool ShowColumnRuler { get; set; }
    [ObservableProperty] public partial int ColumnRulerPosition { get; set; } = 120;
    [ObservableProperty] public partial bool ShowFolding { get; set; } = true;
    [ObservableProperty] public partial bool SplitEveryXamlFile { get; set; }
    [ObservableProperty] public partial bool ScrollBelowDocument { get; set; }
    [ObservableProperty] public partial bool CutCopyWholeLine { get; set; } = true;
    [ObservableProperty] public partial bool EnableTextDragDrop { get; set; } = true;
    [ObservableProperty] public partial bool HideCursorWhileTyping { get; set; }
    [ObservableProperty] public partial bool TrimTrailingWhitespace { get; set; }
    [ObservableProperty] public partial bool EnsureFinalNewline { get; set; }
    /// <summary>Format on save and the code cleanup profile. It raises its own change notifications, and the shell saves on them.</summary>
    public FormattingPreferences Formatting { get; } = new();
    [ObservableProperty] public partial bool AutoSave { get; set; }
    [ObservableProperty] public partial int AutoSaveDelaySeconds { get; set; } = 2;
    [ObservableProperty] public partial bool AutoCloseBrackets { get; set; } = true;
    [ObservableProperty] public partial bool SmartBackspace { get; set; } = true;
    [ObservableProperty] public partial bool IndentPastedLines { get; set; } = true;
    [ObservableProperty] public partial bool FillDocumentationComments { get; set; } = true;
    [ObservableProperty] public partial bool HighlightMatchingBrackets { get; set; } = true;
    [ObservableProperty]
    public partial bool ColourBracketPairs { get; set; } = true;
    [ObservableProperty]
    public partial bool PreviewOnClick { get; set; }
    [ObservableProperty]
    public partial bool FormatWhileTyping { get; set; } = true;

    /// <summary>Changing the name in one tag of a XAML element changes it in the other.</summary>
    [ObservableProperty]
    public partial bool LinkXamlTags { get; set; } = true;
    [ObservableProperty]
    public partial bool AddUsingsOnPaste { get; set; } = true;
    [ObservableProperty]
    public partial bool ShowProblemsInLines { get; set; }
    [ObservableProperty]
    public partial bool CheckSpelling { get; set; }
    [ObservableProperty] public partial bool ShowIndentationGuides { get; set; } = true;
    [ObservableProperty]
    public partial bool HighlightUses { get; set; } = true;

    [ObservableProperty] public partial bool HighlightOccurrences { get; set; } = true;
    [ObservableProperty] public partial bool ControlClickNavigation { get; set; } = true;
    [ObservableProperty] public partial bool CompleteWhileTyping { get; set; } = true;
    [ObservableProperty] public partial bool PostfixTemplates { get; set; } = true;
    [ObservableProperty] public partial bool ShowMarkerBar { get; set; } = true;
    [ObservableProperty] public partial bool ShowNavigationBar { get; set; } = true;
    [ObservableProperty] public partial bool AutoRefreshProject { get; set; } = true;
    [ObservableProperty] public partial DocumentLayout MarkdownLayout { get; set; } = DocumentLayout.Split;
    [ObservableProperty] public partial DocumentLayout TableLayout { get; set; } = DocumentLayout.Preview;

    // Values typed into the settings page are kept inside ranges the editor can draw.
    partial void OnFontSizeChanged(double value) { if (!double.IsFinite(value) || value < MinimumFontSize || value > MaximumFontSize) FontSize = Math.Clamp(double.IsFinite(value) ? value : 13, MinimumFontSize, MaximumFontSize); }
    partial void OnTabSizeChanged(int value) { if (value is < 1 or > 16) TabSize = Math.Clamp(value, 1, 16); }
    partial void OnColumnRulerPositionChanged(int value) { if (value is < 1 or > 400) ColumnRulerPosition = Math.Clamp(value, 1, 400); }
    partial void OnAutoSaveDelaySecondsChanged(int value) { if (value is < 1 or > 600) AutoSaveDelaySeconds = Math.Clamp(value, 1, 600); }

    /// <summary>The configured font; a family that is not installed falls back to the next one in the list, then to Consolas.</summary>
    public FontFamily EditorFont => new(FontFamily + ", Consolas");

    /// <summary>
    /// <see cref="EditorFont"/> with the chosen height of line, for the text itself. What stands beside the text or over it, such as a
    /// hint or a popup, takes <see cref="EditorFont"/>.
    /// </summary>
    [ObservableProperty]
    public partial FontFamily EditorLineFont { get; private set; }

    /// <summary>
    /// <see cref="FontWeight"/> as WPF takes it.
    /// </summary>
    public System.Windows.FontWeight EditorFontWeight => System.Windows.FontWeight.FromOpenTypeWeight(FontWeight);

    /// <summary>
    /// The heights of line the settings page offers, in percent.
    /// </summary>
    public static IReadOnlyList<int> LineSpacings { get; } = [90, 100, 110, 120, 130, 140, 150, 175, 200];

    public static IReadOnlyList<int> TabSizes { get; } = [2, 3, 4, 8];
    public static IReadOnlyList<int> AutoSaveDelays { get; } = [1, 2, 5, 10, 30, 60];
    public static IReadOnlyList<double> FontSizes { get; } = [9, 10, 11, 12, 13, 14, 15, 16, 18, 20, 22, 24];

    public void Load(EditorSettings settings)
    {
        FontWeight = settings.FontWeight;
        ShouldDrawLigatures = settings.ShouldDrawLigatures;
        LineSpacingPercent = settings.LineSpacingPercent;
        ShouldHideDocumentation = settings.ShouldHideDocumentation;
        FontFamily = settings.FontFamily; FontSize = settings.FontSize; TabSize = settings.TabSize; InsertSpaces = settings.InsertSpaces;
        ShowLineNumbers = settings.ShowLineNumbers; HighlightCurrentLine = settings.HighlightCurrentLine; WordWrap = settings.WordWrap;
        ShowWhitespace = settings.ShowWhitespace; ShowLineEndings = settings.ShowLineEndings; ShowColumnRuler = settings.ShowColumnRuler;
        ColumnRulerPosition = settings.ColumnRulerPosition; ShowFolding = settings.ShowFolding; ScrollBelowDocument = settings.ScrollBelowDocument;
        SplitEveryXamlFile = settings.SplitEveryXamlFile;
        CutCopyWholeLine = settings.CutCopyWholeLine; EnableTextDragDrop = settings.EnableTextDragDrop; HideCursorWhileTyping = settings.HideCursorWhileTyping;
        TrimTrailingWhitespace = settings.TrimTrailingWhitespace; EnsureFinalNewline = settings.EnsureFinalNewline;
        Formatting.Load(settings.Formatting ?? new());
        AutoSave = settings.AutoSave; AutoSaveDelaySeconds = settings.AutoSaveDelaySeconds;
        AutoCloseBrackets = settings.AutoCloseBrackets; SmartBackspace = settings.SmartBackspace; IndentPastedLines = settings.IndentPastedLines;
        FillDocumentationComments = settings.FillDocumentationComments;
        PreviewOnClick = settings.PreviewOnClick;
        FormatWhileTyping = settings.FormatWhileTyping;
        LinkXamlTags = settings.LinkXamlTags;
        AddUsingsOnPaste = settings.AddUsingsOnPaste;
        CheckSpelling = settings.CheckSpelling;
        ShowProblemsInLines = settings.ShowProblemsInLines;
        HighlightUses = settings.HighlightUses;
        HighlightMatchingBrackets = settings.HighlightMatchingBrackets; ColourBracketPairs = settings.ColourBracketPairs; ShowIndentationGuides = settings.ShowIndentationGuides;
        HighlightOccurrences = settings.HighlightOccurrences; ControlClickNavigation = settings.ControlClickNavigation;
        CompleteWhileTyping = settings.CompleteWhileTyping; PostfixTemplates = settings.PostfixTemplates; ShowMarkerBar = settings.ShowMarkerBar;
        ShowNavigationBar = settings.ShowNavigationBar;
        AutoRefreshProject = settings.AutoRefreshProject;
        // A settings file can hold any number.
        MarkdownLayout = Enum.IsDefined(settings.MarkdownLayout) ? settings.MarkdownLayout : DocumentLayout.Split; TableLayout = Enum.IsDefined(settings.TableLayout) ? settings.TableLayout : DocumentLayout.Preview;
        _savedFontFamily = FontFamily;
        OnPropertyChanged(nameof(FontFamilyChoices));
        OnPropertyChanged(nameof(FontWeightChoices));
    }

    public EditorSettings ToSettings() => new()
    {
        FontWeight = FontWeight,
        ShouldDrawLigatures = ShouldDrawLigatures,
        LineSpacingPercent = LineSpacingPercent,
        ShouldHideDocumentation = ShouldHideDocumentation,
        FontFamily = FontFamily, FontSize = FontSize, TabSize = TabSize, InsertSpaces = InsertSpaces, ShowLineNumbers = ShowLineNumbers,
        HighlightCurrentLine = HighlightCurrentLine, WordWrap = WordWrap, ShowWhitespace = ShowWhitespace, ShowLineEndings = ShowLineEndings,
        ShowColumnRuler = ShowColumnRuler, ColumnRulerPosition = ColumnRulerPosition, ShowFolding = ShowFolding, ScrollBelowDocument = ScrollBelowDocument,
        SplitEveryXamlFile = SplitEveryXamlFile,
        CutCopyWholeLine = CutCopyWholeLine, EnableTextDragDrop = EnableTextDragDrop, HideCursorWhileTyping = HideCursorWhileTyping,
        TrimTrailingWhitespace = TrimTrailingWhitespace, EnsureFinalNewline = EnsureFinalNewline, Formatting = Formatting.ToSettings(), AutoSave = AutoSave, AutoSaveDelaySeconds = AutoSaveDelaySeconds,
        AutoCloseBrackets = AutoCloseBrackets, SmartBackspace = SmartBackspace, IndentPastedLines = IndentPastedLines,
        FillDocumentationComments = FillDocumentationComments,
        HighlightUses = HighlightUses,
        FormatWhileTyping = FormatWhileTyping,
        LinkXamlTags = LinkXamlTags,
        ShowProblemsInLines = ShowProblemsInLines,
        HighlightMatchingBrackets = HighlightMatchingBrackets, ColourBracketPairs = ColourBracketPairs, PreviewOnClick = PreviewOnClick, AddUsingsOnPaste = AddUsingsOnPaste, CheckSpelling = CheckSpelling, ShowIndentationGuides = ShowIndentationGuides, HighlightOccurrences = HighlightOccurrences,
        ControlClickNavigation = ControlClickNavigation, CompleteWhileTyping = CompleteWhileTyping,
        ShowNavigationBar = ShowNavigationBar,
        PostfixTemplates = PostfixTemplates, ShowMarkerBar = ShowMarkerBar, AutoRefreshProject = AutoRefreshProject,
        MarkdownLayout = MarkdownLayout, TableLayout = TableLayout
    };

    [RelayCommand] private void Reset() => Load(new EditorSettings());
    [RelayCommand] private void ZoomIn() => FontSize = Math.Min(MaximumFontSize, FontSize + 1);
    [RelayCommand] private void ZoomOut() => FontSize = Math.Max(MinimumFontSize, FontSize - 1);
    [RelayCommand] private void ResetZoom() => FontSize = new EditorSettings().FontSize;

    partial void OnFontFamilyChanged(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            FontFamily = EditorSettings.DefaultFontFamily;
        }

        RefreshLineFont();
    }

    partial void OnFontWeightChanged(int value) => FontWeight = Math.Clamp(value, 1, 999);

    partial void OnLineSpacingPercentChanged(int value)
    {
        LineSpacingPercent = Math.Clamp(value, LineSpacings.First(), LineSpacings.Last());
        RefreshLineFont();
    }

    private void RefreshLineFont() => EditorLineFont = LineSpacedFont.Create(EditorFont, LineSpacingPercent);

    private string ProportionalNote() =>
        Fonts.Find(FontFamily) is { Width: FontWidth.Proportional } font
            ? $"{font.Name} is not a fixed-width font, so columns of code will not line up."
            : "";
}
