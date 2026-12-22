using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>A place Peek Definition can show: a definition, or an implementation found with it. Line and column are one-based.</summary>
public sealed record PeekTarget(string Path, int Line, int Column, string Kind, string? LineText = null)
{
    public string FileName => System.IO.Path.GetFileName(Path);
    public string Title => $"{FileName}:{Line}";
}

/// <summary>
/// The Peek Definition card under the caret's line: the code around a definition, read-only, with the other definitions beside it when
/// there are several. A symbol declared in an assembly has no source; the card then shows its signature and documentation.
/// <see cref="AnchorOffset"/> is the offset of the editor text the card was opened at.
/// </summary>
public sealed partial class PeekViewModel : ObservableObject
{
    /// <summary>Files larger than this are not read for a peek; Enter still opens them.</summary>
    public const int MaximumLength = 4_000_000;
    private readonly Func<string, CancellationToken, Task<string?>> _read;
    private readonly Func<PeekTarget, Task> _open;
    private CancellationTokenSource? _reading;

    public PeekViewModel(int anchorOffset, string symbol, IReadOnlyList<PeekTarget> targets, Func<string, CancellationToken, Task<string?>> read, Func<PeekTarget, Task> open, QuickInfoResult? info = null)
    {
        AnchorOffset = anchorOffset;
        Symbol = symbol;
        Targets = targets;
        Info = info;
        _read = read;
        _open = open;
        Selected = targets.FirstOrDefault();
    }

    public int AnchorOffset { get; }
    /// <summary>The name the caret was on, for the card's header.</summary>
    public string Symbol { get; }
    public IReadOnlyList<PeekTarget> Targets { get; }
    public bool HasSeveral => Targets.Count > 1;
    /// <summary>Set for a symbol without source: what hovering it shows.</summary>
    public QuickInfoResult? Info { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Header))]
    public partial PeekTarget? Selected { get; set; }

    /// <summary>The text of <see cref="Selected"/>'s file, or null until it has been read or when it cannot be.</summary>
    [ObservableProperty]
    public partial string? Text { get; private set; }

    [ObservableProperty]
    public partial string? Problem { get; private set; }

    public string Header => Selected is { } target ? $"{target.FileName}  ·  line {target.Line}" : Symbol;
    /// <summary>The card closed, by Esc, by opening its file, or because the text under it changed.</summary>
    public event Action? Closed;
    public void Close() => Closed?.Invoke();

    partial void OnSelectedChanged(PeekTarget? value) => LoadAsync(value).Forget(fault => Problem = fault.Message);

    private async Task LoadAsync(PeekTarget? target)
    {
        _reading?.Cancel();
        _reading?.Dispose();
        _reading = new();
        var token = _reading.Token;
        Text = null;
        Problem = null;
        if (target is null) return;
        string? text;
        try
        {
            text = await _read(target.Path, token);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            text = null;
            Problem = exception.Message;
        }
        if (token.IsCancellationRequested) return;
        if (text is null)
        {
            Problem ??= $"{target.FileName} could not be read. Press Enter to open it.";
            return;
        }
        Text = text;
    }

    /// <summary>Opens the selected place in its tab, where it can be edited, and closes the card.</summary>
    [RelayCommand]
    private async Task OpenAsync()
    {
        if (Selected is not { } target) return;
        Close();
        await _open(target);
    }
}
