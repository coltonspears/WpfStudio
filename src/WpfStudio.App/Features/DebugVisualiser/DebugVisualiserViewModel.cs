using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Core.Debugging.DebugVisualiser;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.App.Features.DebugVisualiser;

/// <summary>What the value visualisers need from the shell: the clipboard, the save dialog, and a word in the status bar.</summary>
public interface IDebugVisualiserHost
{
    IClipboardService Clipboard { get; }
    IFileDialogService Files { get; }
    void ReportStatus(string status);
    /// <summary>The overlay opened or closed; the designer's native preview must not cover it.</summary>
    void VisualiserOverlayChanged(bool isOpen);
}

/// <summary>
/// The overlay that shows one debugger value whole: a string in <see cref="Text"/>, a collection in <see cref="Table"/>.
/// A string opened from a table cell is shown over the table, and Back returns to it. Everything shown was read at one
/// stop of the program, so the overlay closes, saying why, when the program runs on or the session ends.
/// </summary>
public sealed partial class DebugVisualiserViewModel : ObservableObject, IDisposable
{
    private readonly IDebugVisualiserHost host;
    private readonly IMessenger messenger;
    private IDebugVisualiserSource? source;
    private CancellationTokenSource? reading;
    private bool disposed;

    public DebugVisualiserViewModel(IDebugVisualiserHost host, IMessenger messenger)
    {
        this.host = host;
        this.messenger = messenger;
        messenger.Register<DebugVisualiserViewModel, DebugVisualiserMessage>(this, static (visualiser, message) =>
            visualiser.OpenAsync(message.Value, message.Kind, message.Source).Forget(visualiser.ReportFault));
    }

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value) => host.VisualiserOverlayChanged(value);

    /// <summary>The expression or member name of the value shown.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string TypeName { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextShown), nameof(IsTableShown), nameof(CanGoBack))]
    public partial DebugVisualiserTextViewModel? Text { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTextShown), nameof(IsTableShown), nameof(CanGoBack))]
    public partial DebugVisualiserTableViewModel? Table { get; private set; }

    /// <summary>Reading the full text or the first page; the body shows once it is in.</summary>
    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Why the value could not be shown; empty when it is.</summary>
    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    public bool IsTextShown => Text is not null;
    public bool IsTableShown => Text is null && Table is not null;
    /// <summary>A cell's text is shown over its table.</summary>
    public bool CanGoBack => Text is not null && Table is not null;

    /// <summary>Opens a value; anything shown before is closed first, since it may belong to an earlier stop.</summary>
    public async Task OpenAsync(DebugVisualiserValue value, DebugVisualiserKind kind, IDebugVisualiserSource from)
    {
        if (disposed || kind == DebugVisualiserKind.None) return;
        Release();
        source = from;
        source.Expired += OnExpired;
        reading = new CancellationTokenSource();
        var cancellation = reading.Token;
        Title = value.Name;
        TypeName = value.Type;
        Error = "";
        Text = null;
        Table = null;
        IsOpen = true;
        IsLoading = true;
        try
        {
            if (kind == DebugVisualiserKind.Text)
            {
                var text = await DebugVisualiserTextViewModel.CreateAsync(value, from, host, cancellation);
                if (!cancellation.IsCancellationRequested) Text = text;
            }
            else
            {
                var table = new DebugVisualiserTableViewModel(new DebugVisualiserCollectionReader(from, value), value.Name, host, OpenCellAsync, cancellation);
                await table.LoadMoreAsync();
                if (!cancellation.IsCancellationRequested) Table = table;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!cancellation.IsCancellationRequested) Error = "The value could not be read: " + ex.Message;
        }
        finally
        {
            if (!cancellation.IsCancellationRequested) IsLoading = false;
        }
    }

    /// <summary>Shows a string cell whole, over the table; Back returns to the table where it was.</summary>
    private async Task OpenCellAsync(DebugVisualiserCell cell)
    {
        if (cell.Value is not { } value || source is not { } from || reading is not { } current) return;
        IsLoading = true;
        try
        {
            var text = await DebugVisualiserTextViewModel.CreateAsync(value, from, host, current.Token);
            if (!current.IsCancellationRequested) Text = text;
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        finally
        {
            if (!current.IsCancellationRequested) IsLoading = false;
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (CanGoBack) Text = null;
    }

    /// <summary>Closes the overlay (Esc). Reading still under way is cancelled.</summary>
    [RelayCommand]
    private void Close()
    {
        Release();
        Text = null;
        Table = null;
        Error = "";
        IsLoading = false;
        IsOpen = false;
    }

    private void OnExpired(string reason)
    {
        if (!IsOpen) return;
        Close();
        host.ReportStatus("Closed the value viewer because " + reason + ". Pause again and choose View to see the value now.");
    }

    private void ReportFault(Exception ex) => host.ReportStatus("The value viewer failed: " + ex.Message);

    private void Release()
    {
        reading?.Cancel();
        reading?.Dispose();
        reading = null;
        if (source is { } old)
        {
            old.Expired -= OnExpired;
            (old as IDisposable)?.Dispose();
        }
        source = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        messenger.UnregisterAll(this);
        Release();
    }
}
