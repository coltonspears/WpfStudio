using System.Text;

namespace WpfStudio.App.Features.Output;

/// <summary>Who writes to the Output pane; the pane keeps a log of each.</summary>
public static class OutputSources
{
    public const string General = "General";
    public const string Build = "Build";
    public const string Run = "Run";
    public const string HotReload = "Hot Reload";
    public const string Tests = "Tests";
    public const string Publish = "Publish";
    public const string Benchmarks = "Benchmarks";
    public const string EfCore = "EF Core";
    public const string Scratchpad = "Scratchpad";
}

/// <summary>
/// The lines one source wrote. Lines are added at the end, and whoever shows the log adds them to what it shows: a build writes
/// thousands, and handing over the whole text for each batch is what made the pane slow.
/// </summary>
public sealed class OutputLog(string name)
{
    /// <summary>When a log passes the first length its oldest lines go, down to the second.</summary>
    internal const int MaximumLength = 2_000_000, KeptLength = 1_500_000;
    private readonly StringBuilder _text = new();
    private string? _whole = "";

    public string Name { get; } = name;
    public string Text => _whole ??= _text.ToString();
    /// <summary>This text was added at the end.</summary>
    public event Action<string>? Appended;
    /// <summary>The log was emptied, or lost its oldest lines: read <see cref="Text"/> again.</summary>
    public event Action? Replaced;

    /// <summary>
    /// Adds a line at the end.
    /// </summary>
    /// <param name="line">The line, without its end.</param>
    public void Append(string line) => Write(line + Environment.NewLine);

    /// <summary>
    /// Adds text that has its own line breaks.
    /// </summary>
    public void Write(string added)
    {
        _text.Append(added);
        _whole = null;
        if (_text.Length <= MaximumLength)
        {
            Appended?.Invoke(added);
            return;
        }
        var kept = Text[^KeptLength..];
        kept = kept[(kept.IndexOf('\n') + 1)..];
        _text.Clear().Append(kept);
        _whole = kept;
        Replaced?.Invoke();
    }

    public void Clear()
    {
        if (_text.Length == 0) return;
        _text.Clear();
        _whole = "";
        Replaced?.Invoke();
    }

    public override string ToString() => Name;
}
