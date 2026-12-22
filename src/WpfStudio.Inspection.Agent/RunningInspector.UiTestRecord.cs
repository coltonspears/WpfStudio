using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Inspection.UiTestRecord;

namespace WpfStudio.Inspection.Agent;

/// <summary>
/// Recording a UI test. While a recording runs, class handlers observe the application's input and controls (see
/// <see cref="UiTestHooks"/>); a pump sends the finished steps to the IDE as notifications, and stopping returns them all.
/// </summary>
internal sealed partial class RunningInspector
{
    private readonly object _uiTestGate = new();
    private UiTestRecording? _uiTest;
    private long _uiTestRecordings;
    private bool _uiTestDisposed;

    /// <summary>Writes a notification to the IDE. The connection sets it, and serializes it with its responses.</summary>
    internal Func<InspectionMessage, Task>? UiTestRecordNotify { get; set; }

    public Task<UiTestRecordState> StartUiTestRecordingAsync(UiTestRecordStartRequest request)
    {
        UiTestRecording? previous;
        UiTestRecording recording;
        lock (_uiTestGate)
        {
            if (_uiTestDisposed) return Task.FromResult(new UiTestRecordState(false, _uiTestRecordings, 0, false, "Inspector disconnected."));
            previous = _uiTest;
            recording = new UiTestRecording(++_uiTestRecordings, request.MaximumSteps, UiTestRecordNotify);
            _uiTest = recording;
        }
        // Starting again drops the recording under way: the IDE asked for a fresh one.
        previous?.End();
        UiTestHooks.Start(recording);
        return Task.FromResult(new UiTestRecordState(true, recording.Recording, 0, false,
            "Recording. Use the application; clicks, typing, selections, check boxes, shortcuts and windows become steps."));
    }

    public async Task<UiTestRecordState> StopUiTestRecordingAsync(UiTestRecordStopRequest request)
    {
        UiTestRecording? recording;
        lock (_uiTestGate)
        {
            recording = _uiTest;
            _uiTest = null;
        }
        if (recording is null) return new(false, _uiTestRecordings, 0, false, "Nothing is being recorded.");
        await recording.FinishAsync().ConfigureAwait(false);
        var steps = recording.Buffer.Snapshot();
        return new(false, recording.Recording, steps.Count, recording.Buffer.CapReached,
            recording.Buffer.CapReached ? CapStatus(recording.Buffer.Maximum) : null, request.Discard ? [] : steps);
    }

    /// <summary>For the inspector's disposal: stops observing at once, without waiting for any dispatcher.</summary>
    private void EndUiTestRecording()
    {
        UiTestRecording? recording;
        lock (_uiTestGate)
        {
            _uiTestDisposed = true;
            recording = _uiTest;
            _uiTest = null;
        }
        recording?.End();
    }

    private static string CapStatus(int maximum) =>
        $"The recording holds {maximum:N0} steps, the most it keeps. Later steps were not recorded.";

    /// <summary>How a check finds an element of the latest tree, and what the element shows now.</summary>
    public async Task<UiTestRecordElementState> DescribeUiTestElementAsync(UiTestRecordDescribeRequest request)
    {
        if (request.NodeId is not { Length: > 0 } id || !_entries.TryGetValue(id, out var entry) || !entry.Target.TryGetTarget(out var target))
            return new(false, "This element is not in the latest tree. Refresh the tree and pick it again.");
        try
        {
            return await OnDispatcherAsync(target.Dispatcher, _ => DescribeUiTestElement(target)).ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            return new(false, Limit(exception.GetBaseException().Message, 500));
        }
    }

    private static UiTestRecordElementState DescribeUiTestElement(DependencyObject target)
    {
        if (target is not (UIElement or ContentElement)) return new(false, "Pick a control or another element the application shows.");
        var step = UiTestHooks.Step(UiTestRecordKinds.Check, target);
        var toggle = target as ToggleButton;
        return new(true, null, step.Target, step.ElementType, step.Window, step.Source, UiTestHooks.TextOf(target),
            target is UIElement { IsEnabled: true } or ContentElement { IsEnabled: true },
            target is UIElement { IsVisible: true } || target is ContentElement,
            toggle?.IsChecked, target is Selector selector ? selector.Items.Count : null, toggle is not null);
    }

    /// <summary>
    /// One recording: its steps, and the pump that sends finished steps to the IDE in order, a few at a time. The class handlers call
    /// in on the application's threads; the buffer is thread-safe and every call does a little work and returns.
    /// </summary>
    private sealed class UiTestRecording
    {
        private readonly Func<InspectionMessage, Task>? _notify;
        private readonly CancellationTokenSource _stop = new();
        private readonly SemaphoreSlim _signal = new(0);
        private readonly Task _pump;
        private int _capAnnounced;

        public UiTestRecording(long recording, int maximumSteps, Func<InspectionMessage, Task>? notify)
        {
            Recording = recording;
            Buffer = new(maximumSteps);
            _notify = notify;
            _pump = notify is null ? Task.CompletedTask : Task.Run(() => PumpAsync(_stop.Token));
        }

        public long Recording { get; }
        public UiTestRecordStepBuffer Buffer { get; }

        public void Add(UiTestRecordStep step) => Finish(Buffer.Add(step));
        public void Typed(DependencyObject field, UiTestRecordStep step) => Finish(Buffer.Typed(field, step));
        public void FocusLeft(DependencyObject field) => Finish(Buffer.FocusLeft(field));

        /// <summary>
        /// Reads the text of fields whose typing ended. A field of this thread is read now; one of another thread is read on its own
        /// dispatcher, and the steps after it wait until it is.
        /// </summary>
        private void Finish(IReadOnlyList<object> ended)
        {
            foreach (object field in ended)
            {
                if (field is not DependencyObject target) continue;
                if (target.CheckAccess()) Complete(target);
                else _ = target.Dispatcher.BeginInvoke(DispatcherPriority.Send, () =>
                {
                    Complete(target);
                    Signal();
                });
            }
            Signal();
        }

        private void Complete(DependencyObject field)
        {
            try
            {
                Buffer.Complete(field, UiTestHooks.TextOf(field));
            }
            catch (Exception exception)
            {
                Buffer.Complete(field, null, "The text could not be read: " + Limit(exception.GetBaseException().Message, 200));
            }
        }

        private void Signal()
        {
            try
            {
                if (_signal.CurrentCount == 0) _signal.Release();
            }
            catch (ObjectDisposedException) { }
            catch (SemaphoreFullException) { }
        }

        private async Task PumpAsync(CancellationToken token)
        {
            try
            {
                while (true)
                {
                    await _signal.WaitAsync(token).ConfigureAwait(false);
                    // Steps that come together, such as typing ended by a click, go in one notification.
                    await Task.Delay(50, token).ConfigureAwait(false);
                    while (Buffer.TakeReady() is var ready)
                    {
                        bool announce = Buffer.CapReached && Interlocked.Exchange(ref _capAnnounced, 1) == 0;
                        if (ready.Count == 0 && !announce) break;
                        await _notify!(InspectionMessage.Create(UiTestRecordProtocol.StepsNotification, 0,
                            new UiTestRecordStepNotification(Recording, ready, Buffer.CapReached, announce ? CapStatus(Buffer.Maximum) : null))).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                // The connection failed; it is being closed. Stopping still returns every step.
            }
        }

        /// <summary>Stops observing and sending. Steps already observed stay in the buffer.</summary>
        public void End()
        {
            UiTestHooks.Stop(this);
            try
            {
                _stop.Cancel();
            }
            catch (ObjectDisposedException) { }
        }

        /// <summary>
        /// Ends the recording and reads the text of every field still being typed into, each on its own dispatcher. The IDE waits a
        /// few seconds for the answer, so a field whose dispatcher is busy for longer is left without its text, and its step says so.
        /// </summary>
        public async Task FinishAsync()
        {
            End();
            try
            {
                await _pump.WaitAsync(TimeSpan.FromMilliseconds(500)).ConfigureAwait(false);
            }
            catch (Exception) { }
            await Task.WhenAll(Buffer.EndAll().Select(ReadAsync)).ConfigureAwait(false);
        }

        private async Task ReadAsync(object field)
        {
            if (field is not DependencyObject target)
            {
                Buffer.Complete(field, null);
                return;
            }
            try
            {
                string? text = await OnDispatcherAsync(target.Dispatcher, _ => UiTestHooks.TextOf(target)).WaitAsync(TimeSpan.FromMilliseconds(1500)).ConfigureAwait(false);
                Buffer.Complete(field, text);
            }
            catch (TimeoutException)
            {
                Buffer.Complete(field, null, "The application was busy, so the text could not be read when recording stopped.");
            }
            catch (Exception exception)
            {
                Buffer.Complete(field, null, "The text could not be read: " + Limit(exception.GetBaseException().Message, 200));
            }
        }
    }

    /// <summary>What UI Automation reads as an element's value: a text box's text, a combo box's text, or a date picker's date.</summary>
    private static string? ValueOf(AutomationPeer? peer) =>
        peer?.GetPattern(PatternInterface.Value) is IValueProvider value ? value.Value : null;
}
