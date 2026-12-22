using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Debugging.DebugVisualiser;

namespace WpfStudio.App.Features.DebugVisualiser;

/// <summary>A way to show the text, as offered in the format picker.</summary>
public sealed record DebugVisualiserFormatChoice(DebugVisualiserTextFormat Format, string Label);

/// <summary>
/// The text visualiser: a string shown whole and unescaped, as text, indented JSON or XML, or as the debugger printed it.
/// It is read-only; copying and saving take what is shown.
/// </summary>
public sealed partial class DebugVisualiserTextViewModel : ObservableObject
{
    /// <summary>Text longer than this is laid out off the UI thread.</summary>
    private const int InlineFormatLength = 20_000;
    private readonly IDebugVisualiserHost host;
    private int formatVersion;

    public static IReadOnlyList<DebugVisualiserFormatChoice> FormatChoices { get; } =
    [
        new(DebugVisualiserTextFormat.Text, "Text"), new(DebugVisualiserTextFormat.Json, "JSON"),
        new(DebugVisualiserTextFormat.Xml, "XML"), new(DebugVisualiserTextFormat.Raw, "As the debugger shows it")
    ];

    private DebugVisualiserTextViewModel(string name, string raw, DebugVisualiserString text, IDebugVisualiserHost host)
    {
        this.host = host;
        Name = name;
        Raw = raw;
        Value = text.Text;
        IsCut = text.IsCut;
        Summary = Count(Value.Length, "character") + " · " + Count(LineCount(Value), "line");
        CutNote = IsCut ? $"The debugger returned only the first {Value.Length.ToString("N0", CultureInfo.CurrentCulture)} characters of this string; the rest is not shown." : "";
        SelectedFormat = FormatChoices.First(choice => choice.Format == DebugVisualiserFormat.Detect(Value, IsCut));
    }

    /// <summary>
    /// Reads a string value whole. netcoredbg prints the whole string in every listing; when an adapter printed only its
    /// start, the value's expression is evaluated again, and whatever that gives that is longer is kept.
    /// </summary>
    public static async Task<DebugVisualiserTextViewModel> CreateAsync(DebugVisualiserValue value, IDebugVisualiserSource source, IDebugVisualiserHost host, CancellationToken cancellationToken)
    {
        var raw = value.Value;
        var text = DebugVisualiserLiteral.Parse(raw) ?? new DebugVisualiserString(raw, false);
        if (text.IsCut && value.EvaluateName.Length > 0 && source.IsCurrent)
        {
            try
            {
                var again = await source.EvaluateAsync(value.EvaluateName, cancellationToken);
                if (DebugVisualiserLiteral.Parse(again.Value) is { } whole && (!whole.IsCut || whole.Text.Length > text.Text.Length))
                {
                    text = whole;
                    raw = again.Value;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { } // The part already printed is still worth showing, marked as cut.
        }
        return new(value.Name, raw, text, host);
    }

    public string Name { get; }
    /// <summary>The literal as the debugger printed it.</summary>
    public string Raw { get; }
    /// <summary>The real text: unescaped, whole unless <see cref="IsCut"/>.</summary>
    public string Value { get; }
    public bool IsCut { get; }
    /// <summary>Says how much the debugger returned of a string it did not return whole; empty otherwise.</summary>
    public string CutNote { get; }
    /// <summary>Length and line count of the real text.</summary>
    public string Summary { get; }
    public IReadOnlyList<DebugVisualiserFormatChoice> Formats => FormatChoices;

    [ObservableProperty]
    public partial DebugVisualiserFormatChoice SelectedFormat { get; set; }

    partial void OnSelectedFormatChanged(DebugVisualiserFormatChoice value) => Formatting = ApplyAsync(value.Format);
    /// <summary>The layout in progress for the chosen format; done once <see cref="Shown"/> has it.</summary>
    public Task Formatting { get; private set; } = Task.CompletedTask;

    /// <summary>What the view shows, in the chosen format.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLineNumbers))]
    public partial string Shown { get; private set; } = "";

    /// <summary>Where JSON or XML stops being valid; the text is then shown as it is.</summary>
    [ObservableProperty]
    public partial string FormatError { get; private set; } = "";

    /// <summary>The highlighting the view applies: json, xml or text.</summary>
    [ObservableProperty]
    public partial string Language { get; private set; } = "text";

    [ObservableProperty]
    public partial bool WordWrap { get; set; } = true;

    /// <summary>A message after Copy or Save: what happened, or what went wrong and what to do.</summary>
    [ObservableProperty]
    public partial string Notice { get; private set; } = "";

    public bool ShowLineNumbers => Shown.Contains('\n', StringComparison.Ordinal);

    private async Task ApplyAsync(DebugVisualiserTextFormat format)
    {
        var version = ++formatVersion;
        var result = format switch
        {
            DebugVisualiserTextFormat.Raw => new DebugVisualiserFormatted(Raw),
            DebugVisualiserTextFormat.Text => new DebugVisualiserFormatted(Value),
            _ when Value.Length <= InlineFormatLength => DebugVisualiserFormat.Apply(Value, format),
            _ => await Task.Run(() => DebugVisualiserFormat.Apply(Value, format))
        };
        if (version != formatVersion) return; // Another format was chosen while this one was laid out.
        Shown = result.Text;
        FormatError = result.Error ?? "";
        Language = format switch { DebugVisualiserTextFormat.Json => "json", DebugVisualiserTextFormat.Xml => "xml", _ => "text" };
    }

    /// <summary>Copies what is shown: the real text, or its JSON or XML layout, or the literal in the raw view.</summary>
    [RelayCommand]
    private void Copy() => Notice = host.Clipboard.TrySetText(Shown)
        ? "Copied " + Count(Shown.Length, "character") + "." : "The clipboard is in use by another application. Try again.";

    /// <summary>Copies the real text as a C# string literal, ready to paste into code or a test.</summary>
    [RelayCommand]
    private void CopyAsLiteral() => Notice = host.Clipboard.TrySetText(DebugVisualiserLiteral.ToCSharpLiteral(Value))
        ? "Copied as a C# string literal." : "The clipboard is in use by another application. Try again.";

    /// <summary>Saves what is shown to a file the user picks, as UTF-8.</summary>
    [RelayCommand]
    private async Task SaveAsAsync()
    {
        var (extension, filter) = SelectedFormat.Format switch
        {
            DebugVisualiserTextFormat.Json => (".json", "JSON files (*.json)|*.json|All files (*.*)|*.*"),
            DebugVisualiserTextFormat.Xml => (".xml", "XML files (*.xml)|*.xml|All files (*.*)|*.*"),
            _ => (".txt", "Text files (*.txt)|*.txt|All files (*.*)|*.*")
        };
        var path = await host.Files.SaveFileAsync("Save the value", filter, DebugVisualiserFile.SuggestedName(Name, extension));
        if (string.IsNullOrEmpty(path)) return;
        var shown = Shown;
        try
        {
            await File.WriteAllTextAsync(path, shown, new UTF8Encoding(false));
            Notice = "Saved to " + path + ".";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notice = "Could not save the file: " + ex.Message + " Choose another place.";
        }
    }

    private static int LineCount(string text)
    {
        if (text.Length == 0) return 0;
        var lines = 1;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] == '\n') lines++;
            else if (text[index] == '\r' && (index + 1 == text.Length || text[index + 1] != '\n')) lines++;
        }
        return lines;
    }

    internal static string Count(int count, string noun) => count.ToString("N0", CultureInfo.CurrentCulture) + " " + noun + (count == 1 ? "" : "s");
}

/// <summary>File names offered when a value is saved or exported.</summary>
internal static class DebugVisualiserFile
{
    /// <summary>The value's name with anything a file name cannot hold, or would read oddly, replaced; "value" for a name with nothing left.</summary>
    public static string SuggestedName(string name, string extension)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var c in name) builder.Append(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_');
        var stem = builder.ToString().Trim('_', '.');
        return (stem.Length == 0 ? "value" : stem.Length > 60 ? stem[..60] : stem) + extension;
    }
}
