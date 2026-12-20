using System.ComponentModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Core.Debugging.DebugVisualiser;

namespace WpfStudio.Runtime.Debugging;

/// <summary>
/// The debugger wants a value shown in a visualiser: a string as text, a collection as a table. The shell owns the
/// overlay; <paramref name="Source"/> reads the value's members and evaluates its expression at the stop it was read at.
/// Sent on the UI thread.
/// </summary>
public sealed record DebugVisualiserMessage(DebugVisualiserValue Value, DebugVisualiserKind Kind, IDebugVisualiserSource Source);

/// <summary>Opening a Locals, Watches or Immediate row in a visualiser.</summary>
public sealed partial class DebuggerViewModel
{
    /// <summary>Asks the shell to show the row in the visualiser that fits it. A row from an earlier stop is not opened: its members are gone.</summary>
    [RelayCommand]
    private void Visualise(DebugVariableViewModel? row)
    {
        if (row is not { CanVisualise: true }) return;
        if (row.ReadAt != stopVersion || !IsStopped)
        {
            Error = "The program has moved on since this value was read. Evaluate it again to view it.";
            return;
        }
        var value = new DebugVisualiserValue(row.Name, row.Value, row.Type ?? "", row.Reference, row.EvaluateName);
        messenger.Send(new DebugVisualiserMessage(value, row.VisualiserKind, new VisualiserSource(this, row.ReadAt, row.FrameId ?? SelectedFrame?.Id)));
    }

    /// <summary>
    /// Reads for a visualiser through the same <c>variables</c> requests the tree uses, and <c>evaluate</c> for a value
    /// printed only in part. It stops reading, and says why once, as soon as the program moves on: a <c>stopped</c> or
    /// <c>continued</c> event, the end of the session, or a step the pane started.
    /// </summary>
    private sealed class VisualiserSource : IDebugVisualiserSource, IDisposable
    {
        private readonly DebuggerViewModel debugger;
        private readonly int version;
        private readonly int? frameId;
        private bool expired;

        public VisualiserSource(DebuggerViewModel debugger, int version, int? frameId)
        {
            this.debugger = debugger;
            this.version = version;
            this.frameId = frameId;
            debugger.session.EventReceived += OnEvent;
            debugger.PropertyChanged += OnDebuggerChanged;
        }

        public event Action<string>? Expired;
        public bool IsCurrent => !expired && debugger.stopVersion == version && debugger.IsStopped;

        public async Task<IReadOnlyList<DebugVisualiserValue>> ReadChildrenAsync(int reference, int start, int count, CancellationToken cancellationToken)
        {
            EnsureCurrent();
            var values = await debugger.client.GetVariablesAsync(reference, start, count, cancellationToken);
            EnsureCurrent();
            return [.. values.Select(value => new DebugVisualiserValue(value.Name, value.Value, value.Type, value.VariablesReference, value.EvaluateName))];
        }

        /// <summary>
        /// netcoredbg ignores the context and prints the whole string anyway; an adapter that advertises the
        /// <c>clipboard</c> context is asked in it, since that is the one meant for the full value.
        /// </summary>
        public async Task<DebugVisualiserValue> EvaluateAsync(string expression, CancellationToken cancellationToken)
        {
            EnsureCurrent();
            if (frameId is not { } frame) throw new InvalidOperationException("There is no frame selected to evaluate the value in.");
            var capabilities = debugger.session.Capabilities;
            var context = capabilities.ValueKind == JsonValueKind.Object && capabilities.TryGetProperty("supportsClipboardContext", out var clipboard) && clipboard.ValueKind == JsonValueKind.True ? "clipboard" : "watch";
            var value = await debugger.client.EvaluateAsync(expression, frame, context, cancellationToken);
            EnsureCurrent();
            return new(expression, value.Result, value.Type, value.VariablesReference, expression);
        }

        private void EnsureCurrent()
        {
            if (!IsCurrent) throw new InvalidOperationException("The program has moved on since this value was read, so it can no longer be read.");
        }

        // Raised on the adapter's reader thread; the reason is decided there, the rest happens on the UI thread.
        private void OnEvent(DebugEvent message)
        {
            var reason = message.Name switch
            {
                "stopped" or "continued" => "the program ran on since the value was read",
                "terminated" or "exited" => "the debugging session ended",
                _ => null
            };
            if (reason is not null) debugger.dispatcher.Post(() => Expire(reason));
        }

        private void OnDebuggerChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IsActive) && !debugger.IsActive) Expire("the debugging session ended");
            else if (e.PropertyName == nameof(IsStopped) && !debugger.IsStopped) Expire("the program ran on since the value was read");
        }

        private void Expire(string reason)
        {
            if (expired) return;
            Dispose();
            Expired?.Invoke(reason);
        }

        /// <summary>The visualiser closed: stop listening, and read nothing more.</summary>
        public void Dispose()
        {
            expired = true;
            debugger.session.EventReceived -= OnEvent;
            debugger.PropertyChanged -= OnDebuggerChanged;
        }
    }
}
