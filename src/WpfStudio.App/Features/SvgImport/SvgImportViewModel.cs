using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf.SvgImport;

namespace WpfStudio.App.Features.SvgImport;

/// <summary>What the SVG importer needs from the shell.</summary>
public interface ISvgImportHost
{
    /// <summary>The editor the result is inserted into, and an open .svg file the importer starts from.</summary>
    EditorViewModel? ActiveDocument { get; }
    Task OpenDocumentAsync(string path);
    void ShowStatus(string status);
    /// <summary>The overlay opened or closed, which the designer's native preview must make room for.</summary>
    void SvgImportOverlayChanged(bool isOpen);
}

/// <summary>One entry of the output dropdown; path data only is offered when the picture allows it.</summary>
public sealed partial class SvgImportOutputChoice(SvgImportOutput kind, string text, string description) : ObservableObject
{
    public SvgImportOutput Kind => kind;
    public string Text => text;
    public string Description => description;

    [ObservableProperty]
    public partial bool IsAvailable { get; set; } = true;

    /// <summary>Why the choice is not available for this picture; the dropdown shows it as a tooltip.</summary>
    [ObservableProperty]
    public partial string? Reason { get; set; }
}

/// <summary>
/// Import SVG as XAML: the source (a file, the clipboard or typed text), the output form and its options, and the result,
/// converted off the UI thread whenever any of them changes, with the previous conversion cancelled. The SVG is read once per
/// source text; changing an option only writes it again.
/// </summary>
public sealed partial class SvgImportViewModel : ObservableObject
{
    private readonly ISvgImportHost _host;
    private readonly IFileDialogService _files;
    private readonly IClipboardService _clipboard;
    private readonly IUiDispatcher _dispatcher;
    private CancellationTokenSource? _conversion;
    /// <summary>The last source text read and what it gave, so an option change does not read the SVG again.</summary>
    private SvgImportRead? _read;

    private sealed record SvgImportRead(string Source, SvgImportPicture? Picture, string? Error);

    public SvgImportViewModel(ISvgImportHost host, IFileDialogService files, IClipboardService clipboard, IUiDispatcher dispatcher)
    {
        _host = host;
        _files = files;
        _clipboard = clipboard;
        _dispatcher = dispatcher;
        Outputs =
        [
            new(SvgImportOutput.DrawingImage, "DrawingImage resource", "A keyed DrawingImage for Image.Source, menus and buttons"),
            new(SvgImportOutput.Viewbox, "Viewbox with paths", "A Viewbox of shapes to place in a layout; it can take its colour from Foreground"),
            new(SvgImportOutput.PathData, "Path data only", "One keyed Geometry for a Path, for single-colour pictures without strokes"),
        ];
        SelectedOutput = Outputs[0];
    }

    public IReadOnlyList<SvgImportOutputChoice> Outputs { get; }
    /// <summary>Why path data only is not offered for this picture, shown under the dropdown.</summary>
    public string? PathDataReason => Outputs[2].Reason;
    public IReadOnlyList<int> DecimalChoices { get; } = [0, 1, 2, 3, 4];
    /// <summary>How long typing settles before a conversion starts; tests set it to zero.</summary>
    public TimeSpan ConvertDelay { get; set; } = TimeSpan.FromMilliseconds(150);
    /// <summary>The conversion started by the last change, for tests to await.</summary>
    public Task LastConversion { get; private set; } = Task.CompletedTask;

    // ------------------------------------------------------------------ The overlay

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    partial void OnIsOpenChanged(bool value) => _host.SvgImportOverlayChanged(value);

    /// <summary>
    /// Opens the importer. An open .svg document is the source; otherwise SVG text on the clipboard is, read once the overlay
    /// has shown so a busy clipboard never holds up the opening.
    /// </summary>
    public void Open()
    {
        IsOpen = true;
        InsertAtCaretCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(InsertTarget));
        if (_host.ActiveDocument is { State.Extension: ".svg" } svg)
        {
            SetSource(svg.State.Content, svg.State.Path);
            return;
        }
        _dispatcher.Post(PrefillFromClipboard);
    }

    private void PrefillFromClipboard()
    {
        if (!IsOpen) return;
        string? text;
        try
        {
            text = _clipboard.TryGetText();
        }
        catch (Exception)
        {
            return;
        } // another application can hold the clipboard; prefilling is only a convenience
        if (SvgImportConverter.LooksLikeSvg(text) && text != Source)
        {
            SourceName = "the clipboard";
            Source = text!;
        }
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    // ------------------------------------------------------------------ Source

    [ObservableProperty]
    public partial string Source { get; set; } = "";

    partial void OnSourceChanged(string value) => ScheduleConversion();

    /// <summary>Where the source came from, for the summary line: a file name or "the clipboard".</summary>
    [ObservableProperty]
    public partial string? SourceName { get; private set; }

    private void SetSource(string text, string path)
    {
        SourceName = Path.GetFileName(path);
        ResourceKey = SvgImportConverter.ResourceKeyFromFileName(path);
        Source = text;
    }

    [RelayCommand]
    private async Task OpenFileAsync()
    {
        var path = await _files.OpenFileAsync("Open an SVG file", "SVG files|*.svg|All files|*.*");
        if (path is null) return;
        try
        {
            if (new FileInfo(path).Length > SvgImportReader.MaxInputLength)
            {
                Error = $"{Path.GetFileName(path)} is larger than 5 MB, which is more than the importer reads. Simplify it in a vector editor first.";
                return;
            }
            SetSource(await File.ReadAllTextAsync(path), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"{Path.GetFileName(path)} could not be read: {ex.Message}";
        }
    }

    [RelayCommand]
    private void Paste()
    {
        var text = _clipboard.TryGetText();
        if (string.IsNullOrEmpty(text))
        {
            _host.ShowStatus("The clipboard holds no text, or another application is using it. Try again.");
            return;
        }
        SourceName = "the clipboard";
        Source = text;
    }

    // ------------------------------------------------------------------ Options

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesKey), nameof(KeyProblem), nameof(CanFreeze), nameof(ForegroundReason), nameof(CanUseForeground))]
    [NotifyCanExecuteChangedFor(nameof(SaveAsDictionaryCommand))]
    public partial SvgImportOutputChoice SelectedOutput { get; set; }

    partial void OnSelectedOutputChanged(SvgImportOutputChoice value) => ScheduleConversion();

    /// <summary>The Viewbox form goes into a layout and has no key.</summary>
    public bool UsesKey => SelectedOutput.Kind != SvgImportOutput.Viewbox;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyProblem))]
    public partial string ResourceKey { get; set; } = "Icon";

    partial void OnResourceKeyChanged(string value) => ScheduleConversion();
    /// <summary>Why the key cannot be used, shown under the box as it is typed.</summary>
    public string? KeyProblem => UsesKey ? SvgImportConverter.ResourceKeyProblem(ResourceKey) : null;

    [ObservableProperty]
    public partial int Decimals { get; set; } = 2;

    partial void OnDecimalsChanged(int value) => ScheduleConversion();

    [ObservableProperty]
    public partial bool UseForeground { get; set; }

    partial void OnUseForegroundChanged(bool value) => ScheduleConversion();

    /// <summary>Why the colour cannot come from Foreground, or null when it can.</summary>
    public string? ForegroundReason => SelectedOutput.Kind != SvgImportOutput.Viewbox
        ? "Only the Viewbox form can take its colour from Foreground."
        : _read?.Picture?.ForegroundUnavailableReason is { } reason ? "Not for this picture: " + reason + "." : null;

    public bool CanUseForeground => ForegroundReason is null;

    [ObservableProperty]
    public partial bool Freeze { get; set; }

    partial void OnFreezeChanged(bool value) => ScheduleConversion();
    public bool CanFreeze => SelectedOutput.Kind == SvgImportOutput.DrawingImage;

    // ------------------------------------------------------------------ Result

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InsertAtCaretCommand), nameof(CopyCommand), nameof(SaveAsDictionaryCommand))]
    public partial string Xaml { get; private set; } = "";

    /// <summary>What was converted and skipped: "12 paths, 2 gradients; skipped: 1 text element".</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = "";

    [ObservableProperty]
    public partial string Notes { get; private set; } = "";

    [ObservableProperty]
    public partial string? Error { get; private set; }

    /// <summary>True from a change of the source or an option until its conversion lands; the result is stale meanwhile.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InsertAtCaretCommand), nameof(CopyCommand), nameof(SaveAsDictionaryCommand))]
    public partial bool IsConverting { get; private set; }

    /// <summary>The output form the current <see cref="Xaml"/> was written in, for the preview.</summary>
    [ObservableProperty]
    public partial SvgImportOutput XamlOutput { get; private set; }

    public SvgImportSettings Settings => new(SelectedOutput.Kind, ResourceKey, Decimals, UseForeground && CanUseForeground, Freeze && CanFreeze);

    private void ScheduleConversion()
    {
        _conversion?.Cancel();
        if (string.IsNullOrWhiteSpace(Source))
        {
            _conversion = null;
            IsConverting = false;
            Xaml = "";
            Summary = "";
            Notes = "";
            Error = null;
            LastConversion = Task.CompletedTask;
            return;
        }
        var cancellation = _conversion = new CancellationTokenSource();
        IsConverting = true;
        LastConversion = ConvertAsync(Source, Settings, cancellation);
    }

    private async Task ConvertAsync(string source, SvgImportSettings settings, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try
        {
            if (ConvertDelay > TimeSpan.Zero) await Task.Delay(ConvertDelay, token);
            var cached = _read;
            var (read, conversion) = await Task.Run(() =>
            {
                var read = cached is not null && string.Equals(cached.Source, source, StringComparison.Ordinal) ? cached : Read(source, token);
                return (read, read.Picture is { } picture ? SvgImportConverter.Write(picture, settings, token) : null);
            }, token);
            if (!ReferenceEquals(_conversion, cancellation)) return; // a newer change owns the result
            _read = read;
            Apply(read, conversion, settings);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!ReferenceEquals(_conversion, cancellation)) return;
            Xaml = "";
            Summary = "";
            Notes = "";
            Error = "The SVG could not be converted: " + ex.Message;
        }
        finally
        {
            // Only the newest conversion is still referenced (and cancelled by the next change); older ones are done with.
            if (ReferenceEquals(_conversion, cancellation))
            {
                IsConverting = false;
                _conversion = null;
            }
            cancellation.Dispose();
        }
    }

    private static SvgImportRead Read(string source, CancellationToken token)
    {
        try
        {
            return new(source, SvgImportReader.Read(source, token), null);
        }
        catch (InvalidDataException ex)
        {
            return new(source, null, ex.Message);
        }
    }

    private void Apply(SvgImportRead read, SvgImportConversion? conversion, SvgImportSettings settings)
    {
        var output = settings.Output;
        _xamlKey = settings.ResourceKey;
        var pathData = Outputs.First(choice => choice.Kind == SvgImportOutput.PathData);
        if (read.Picture is { } picture)
        {
            pathData.IsAvailable = picture.PathDataUnavailableReason is null;
            pathData.Reason = picture.PathDataUnavailableReason is { } reason ? "Not for this picture: " + reason + "." : null;
        }
        OnPropertyChanged(nameof(PathDataReason));
        OnPropertyChanged(nameof(ForegroundReason));
        OnPropertyChanged(nameof(CanUseForeground));
        // The preview reads both; clearing the XAML first keeps it from loading the old XAML as the new form.
        if (XamlOutput != output)
        {
            Xaml = "";
            XamlOutput = output;
        }
        Xaml = conversion?.Xaml ?? "";
        Error = read.Error ?? conversion?.Error;
        Summary = conversion is null ? "" : (SourceName is { } name ? "From " + name + ": " : "") + conversion.Summary;
        Notes = conversion is null ? "" : string.Join(Environment.NewLine, conversion.Notes);
    }

    // ------------------------------------------------------------------ Placing the result

    /// <summary>The editor Insert at caret writes into, or null when no XAML editor is active.</summary>
    private EditorViewModel? Target => _host.ActiveDocument is { IsXaml: true, IsReadOnly: false } editor ? editor : null;
    public string InsertTarget => Target is { } editor ? "Insert into " + Path.GetFileName(editor.State.Path) + " at the caret" : "Open a XAML file to insert at its caret";

    private bool CanInsert() => Target is not null && HasXaml();

    /// <summary>Inserts the XAML at the caret (over the selection) as one undo step, each line indented like the caret's line.</summary>
    [RelayCommand(CanExecute = nameof(CanInsert))]
    private void InsertAtCaret()
    {
        if (Target is not { } editor || !HasXaml()) return;
        var content = editor.State.Content;
        int start = Math.Clamp(editor.SelectionLength > 0 ? editor.SelectionStart : editor.State.CaretOffset, 0, content.Length);
        int length = editor.SelectionLength > 0 ? Math.Clamp(editor.SelectionLength, 0, content.Length - start) : 0;
        var newLine = content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var text = SvgImportConverter.Indent(Xaml, SvgImportConverter.LineIndentation(content, start), newLine);
        editor.ApplySteps([[new TextReplacement(start, length, text)]]);
        IsOpen = false;
        _host.ShowStatus("Inserted the imported SVG into " + Path.GetFileName(editor.State.Path));
    }

    /// <summary>
    /// True when there is a result and it was written from the source and options on screen: while a change is converting,
    /// the XAML shown is the previous form or key, which must not be inserted, copied or saved as the new one.
    /// </summary>
    private bool HasXaml() => Xaml.Length > 0 && !IsConverting;

    [RelayCommand(CanExecute = nameof(HasXaml))]
    private void Copy()
    {
        if (!HasXaml()) return;
        _host.ShowStatus(_clipboard.TrySetText(Xaml) ? "Copied the XAML" : "The clipboard is in use by another application. Try again.");
    }

    /// <summary>The resource key the current <see cref="Xaml"/> was written with.</summary>
    private string _xamlKey = "";

    // The form of the result, not the one chosen: the two differ until a change of form has converted.
    private bool CanSave() => HasXaml() && XamlOutput != SvgImportOutput.Viewbox;
    /// <summary>What saving writes, for the button's tooltip.</summary>
    public string SaveHint => "A new .xaml file with a ResourceDictionary holding the resource. A Viewbox goes in a layout, so it is not offered for that form.";

    /// <summary>Writes a new resource dictionary file where the user chooses; the save dialog asks before replacing a file.</summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsDictionaryAsync()
    {
        if (!CanSave()) return;
        var xaml = Xaml;
        var path = await _files.SaveFileAsync("Save as resource dictionary", "XAML files|*.xaml", _xamlKey + ".xaml");
        if (path is null) return;
        try
        {
            await AtomicFile.WriteAsync(path, Encoding.UTF8.GetBytes(SvgImportConverter.ResourceDictionary(xaml)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = $"{Path.GetFileName(path)} could not be written: {ex.Message}";
            return;
        }
        IsOpen = false;
        _host.ShowStatus("Saved " + path);
        await _host.OpenDocumentAsync(path);
    }
}
