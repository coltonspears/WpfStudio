using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost.Demo;

/// <summary>
/// One usage video of the view on show: plays its steps, or watches a person, and writes the frames as they come. It
/// runs on the view's dispatcher between the view's own work, and has ended when <see cref="Completion"/> has.
/// </summary>
internal sealed class DemoRecording
{
    /// <summary>The least time a step without narration takes: long enough to see what it did.</summary>
    private const double ShortestStep = 1.2;
    /// <summary>The pause after the narration of a step, before the next one speaks.</summary>
    private const double Breath = 0.45;
    /// <summary>How long a view is watched after something was done to it, even when nothing changes: a command may still be at work.</summary>
    private const double Watch = 2;
    /// <summary>How long a step waits for its element when an earlier step may still be bringing it in.</summary>
    private const double Patience = 3;
    private readonly PreviewScene _scene;
    private readonly PreviewDemoRequest _request;
    private readonly FrameworkElement _viewport;
    private readonly DemoTargets _targets;
    private readonly List<PreviewDemoStepResult> _results = [];
    private readonly CancellationTokenSource _cancel = new();
    private readonly Stopwatch _clock = new();
    private Mp4Writer? _writer;
    private DemoFrames? _frames;
    private volatile PreviewDemoStatus _status;
    private bool _stop;

    // The narration of the step being played, and where in it the next frame begins.
    private short[]? _sound;
    private int _heard;
    private IReadOnlyList<(string Text, double From, double To)> _captions = [];
    private double _captionStart, _captionLength;

    // Whether the view may still be changing by itself. While it may, frames keep to real time; once it has settled the rest of a pause is written at once.
    private bool _settled;
    private int _unchanged;
    private double _watchUntil;
    private bool _acted;
    private double _paceStart;
    private int _paceFrames;
    private string _drawnCaption = "";
    private bool _overlayChanged = true;
    private FrameworkElement? _hovered;

    public DemoRecording(PreviewScene scene, PreviewDemoRequest request)
    {
        _scene = scene;
        _request = request;
        _viewport = scene.Viewport!;
        _targets = new DemoTargets(scene);
        _status = new(PreviewDemoStage.Recording, 0, request.Steps.Count);
    }

    public PreviewDemoStatus Status => _status;
    public Task Completion { get; private set; } = Task.CompletedTask;

    /// <summary>Why <paramref name="request"/> cannot be recorded, or null.</summary>
    public static string? Problem(PreviewDemoRequest request) =>
        request.Width is < 320 or > 1920 || request.Height is < 240 or > 1200 || request.Width % 2 != 0 || request.Height % 2 != 0 ? "A video is 320 to 1920 pixels wide and 240 to 1200 high, both even."
        : request.FramesPerSecond is < 10 or > 60 ? "A video has 10 to 60 frames a second."
        : !request.Live && request.Steps.Count is 0 or > PreviewDemoRequest.MaximumSteps ? $"A usage video has 1 to {PreviewDemoRequest.MaximumSteps} steps."
        : !Path.IsPathRooted(request.VideoPath) || Path.GetDirectoryName(request.VideoPath) is not { } folder || !Directory.Exists(folder) ? "The folder for the video does not exist."
        : null;

    public void Start() => Completion = RunAsync();

    /// <summary>Ends the recording at the next frame. Without <paramref name="keep"/> no file is left.</summary>
    public void Stop(bool keep)
    {
        if (keep) _stop = true;
        else _cancel.Cancel();
    }

    private async Task RunAsync()
    {
        // The caller gets its answer before the first frame is drawn.
        await Dispatcher.Yield(DispatcherPriority.Background);
        DemoListener? listener = null;
        try
        {
            _frames = new DemoFrames(_scene, _targets, _request);
            _writer = new Mp4Writer(_request.VideoPath, _request.Width, _request.Height, _request.FramesPerSecond, !_request.Live && _request.Steps.Any(step => step.AudioPath is not null));
            _clock.Start();
            Wake();
            if (_request.Live)
            {
                listener = new DemoListener(_scene, _targets, () => _clock.Elapsed.TotalSeconds);
                await WatchAsync(listener);
            }
            else await PlayAsync();
            double seconds = _writer.Seconds;
            _writer.Complete();
            // Whoever reads that it is completed moves the file at once, so nothing may hold it any more.
            _writer.Dispose();
            _writer = null;
            _status = _status with { Stage = PreviewDemoStage.Completed, Seconds = seconds, VideoPath = _request.VideoPath, Results = [.. _results], Recorded = listener?.Steps(seconds) };
        }
        catch (OperationCanceledException) { _status = _status with { Stage = PreviewDemoStage.Cancelled, Error = "The recording was cancelled." }; }
        catch (Exception exception) { _status = _status with { Stage = PreviewDemoStage.Failed, Error = exception.GetBaseException().Message }; }
        finally
        {
            _writer?.Dispose();
            listener?.Dispose();
            try { DemoInput.Hover(_hovered, false); }
            // A handler of the view, which has nothing to do with the recording any more.
            catch (Exception) { }
            if (_status.Stage != PreviewDemoStage.Completed)
                try { File.Delete(_request.VideoPath); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }

    // ------------------------------------------------------------------ Playing

    private async Task PlayAsync()
    {
        await AdvanceAsync(0.4);
        for (int index = 0; index < _request.Steps.Count && !_stop; index++)
        {
            var step = _request.Steps[index];
            double start = _writer!.Seconds;
            _status = _status with { Step = index + 1, Results = [.. _results] };
            Speak(step, index);
            string? problem = null;
            try
            {
                await PerformAsync(step);
                if (step.Action is not (PreviewDemoAction.Show or PreviewDemoAction.Point))
                {
                    _acted = true;
                    _watchUntil = _clock.Elapsed.TotalSeconds + Math.Max(Watch, step.Hold);
                    Wake();
                }
            }
            catch (Exception exception) when (exception is not (OperationCanceledException or RecordingException))
            {
                // Whatever a handler of the view throws ends its step, not the video.
                string reason = exception is InvalidOperationException ? exception.Message : "Its handler failed: " + exception.GetBaseException().Message;
                problem = (step.Target is { Length: > 0 } target ? target + ": " : "") + reason;
            }
            double spoken = _sound is null ? 0 : (double)_sound.Length / Mp4Writer.SampleRate + Breath;
            // Silent narration stays up for as long as it takes to read.
            double read = _sound is null && step.Narration.Length > 0 ? 1 + step.Narration.Length / 17d : 0;
            await AdvanceAsync(Math.Max(Math.Max(ShortestStep, Math.Min(step.Hold, 30)), Math.Max(spoken, read)) - (_writer.Seconds - start));
            string? still = null;
            if (_request.StillsDirectory is { } folder)
            {
                still = Path.Combine(folder, $"step-{index + 1:00}.png");
                // The picture stands beside its own text, so it goes without the caption and the pointer's ring.
                _frames!.Caption = "";
                _frames.Step = "";
                _frames.Draw();
                _frames.Save(still);
                _overlayChanged = true;
            }
            _frames!.Outline = null;
            _overlayChanged = true;
            _results.Add(new(Math.Round(start, 3), Math.Round(_writer.Seconds, 3), still, problem));
        }
        _captions = [];
        await AdvanceAsync(0.6);
    }

    private void Speak(PreviewDemoStep step, int index)
    {
        _sound = null;
        _heard = 0;
        if (step.AudioPath is { Length: > 0 } audio) _sound = Mp4Writer.ReadSound(audio);
        _captions = PreviewDemoCaptions.Split(step.Narration);
        _captionStart = _writer!.Seconds;
        _captionLength = _sound is { } sound ? (double)sound.Length / Mp4Writer.SampleRate : 1 + step.Narration.Length / 17d;
        _frames!.Step = $"{index + 1} / {_request.Steps.Count}";
        _overlayChanged = true;
    }

    private async Task PerformAsync(PreviewDemoStep step)
    {
        if (step.Action == PreviewDemoAction.Show) return;
        if (step.Action == PreviewDemoAction.Set && string.Equals(step.Target, DemoTargets.Data, StringComparison.OrdinalIgnoreCase))
        {
            await SetAsync(_scene.Root?.DataContext ?? throw new InvalidOperationException("The view has no data context."), step);
            return;
        }
        if (step.Target is not { Length: > 0 } name) throw new InvalidOperationException($"{step.Action} needs a target.");
        var element = await FindAsync(name, step.Action) ?? throw new InvalidOperationException("No element of the view has this name or text.");
        element.BringIntoView();
        Wake();
        await AdvanceAsync(0.1);
        switch (step.Action)
        {
            case PreviewDemoAction.Point:
                await MoveToAsync(element);
                _frames!.Outline = _targets.BoundsOf(element);
                _overlayChanged = true;
                break;
            case PreviewDemoAction.Click:
            case PreviewDemoAction.DoubleClick:
                await MoveToAsync(element);
                await ClickAsync(element, step.Action == PreviewDemoAction.DoubleClick);
                break;
            case PreviewDemoAction.Type:
                await TypeAsync(element, step.Value ?? "");
                break;
            case PreviewDemoAction.Select:
                await SelectAsync(element, step.Value);
                break;
            case PreviewDemoAction.Set:
                // A slider is dragged by its thumb, and the pointer goes with it.
                var thumb = element is Slider && string.Equals(step.Property, nameof(Slider.Value), StringComparison.OrdinalIgnoreCase)
                    ? DemoTargets.Descendants(element).OfType<Thumb>().FirstOrDefault() : null;
                await MoveToAsync(thumb ?? element);
                await SetAsync(element, step, thumb);
                break;
            case PreviewDemoAction.Expand:
            case PreviewDemoAction.Collapse:
                await MoveToAsync(element, header: true);
                await RippleAsync(() => DemoInput.Expand(element, step.Action == PreviewDemoAction.Expand));
                break;
            case PreviewDemoAction.Scroll:
                await ScrollAsync(element, step.Value);
                break;
            case PreviewDemoAction.Key:
                await MoveToAsync(element);
                DemoInput.PressKey(element, step.Value ?? "");
                Wake();
                break;
        }
    }

    /// <summary>
    /// The element a step is done to. After an earlier step the view may still be loading it, or have it disabled until
    /// something is done, so it gets a moment to appear.
    /// </summary>
    private async Task<FrameworkElement?> FindAsync(string name, PreviewDemoAction action)
    {
        bool used = action is PreviewDemoAction.Click or PreviewDemoAction.DoubleClick or PreviewDemoAction.Type or PreviewDemoAction.Select;
        var element = _targets.Find(name);
        for (double waited = 0; _acted && waited < Patience && (element is null || used && !element.IsEnabled); waited += 0.2)
        {
            Wake();
            await AdvanceAsync(0.2);
            element = _targets.Find(name);
        }
        return element;
    }

    /// <summary>Moves the pointer to the middle of an element, slowing down as it arrives.</summary>
    private async Task MoveToAsync(FrameworkElement element, bool header = false)
    {
        if (_targets.BoundsOf(element) is not { IsEmpty: false } bounds) throw new InvalidOperationException("It is not on the screen.");
        // A person aims at what there is to see: the box of a check box, the text at the start of a wide field, the heading of something tall.
        double reach = header ? 60 : element is CheckBox or RadioButton ? 8 : element is TextBox or PasswordBox or ListBoxItem or DataGridRow ? 90 : double.MaxValue;
        var to = new Point(bounds.Left + Math.Min(bounds.Width / 2, reach), bounds.Top + (header ? Math.Min(bounds.Height / 2, 14) : bounds.Height / 2));
        to = new Point(Math.Max(0, Math.Min(to.X, _viewport.ActualWidth + 400)), Math.Max(0, Math.Min(to.Y, _viewport.ActualHeight + 400)));
        var from = _frames!.Pointer ?? new Point(_viewport.ActualWidth * 0.82, _viewport.ActualHeight + 30 / _frames.Scale);
        if ((to - from).Length > 1)
        {
            if (!ReferenceEquals(_hovered, element)) Hover(null);
            double distance = (to - from).Length * _frames.Scale;
            await AdvanceAsync(Math.Min(0.95, 0.35 + distance / 1400), progress =>
            {
                double eased = progress * progress * (3 - 2 * progress);
                _frames.Pointer = from + (to - from) * eased;
                _overlayChanged = true;
            });
        }
        Hover(element);
        await AdvanceAsync(0.12);
    }

    private void Hover(FrameworkElement? element)
    {
        DemoInput.Hover(_hovered, false);
        _hovered = element;
        DemoInput.Hover(element, true);
        Wake();
    }

    private async Task ClickAsync(FrameworkElement element, bool twice)
    {
        DemoInput.Press(element, true);
        Wake();
        try { await AdvanceAsync(0.12); }
        finally { DemoInput.Press(element, false); }
        await RippleAsync(() => DemoInput.Click(element, twice));
    }

    private async Task RippleAsync(Action action)
    {
        Exception? failure = null;
        try { action(); }
        catch (Exception exception) { failure = exception; }
        Wake();
        await AdvanceAsync(0.4, progress =>
        {
            _frames!.Ripple = Math.Max(0.01, progress);
            _overlayChanged = true;
        });
        _frames!.Ripple = 0;
        _overlayChanged = true;
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private async Task TypeAsync(FrameworkElement element, string text)
    {
        var input = DemoInput.TextInput(element);
        await MoveToAsync(input);
        await RippleAsync(() => DemoInput.SetText(input, ""));
        // As fast as a person types, and a long text faster, so it never takes more than four seconds.
        double each = Math.Min(0.07, 4d / Math.Max(1, text.Length));
        for (int length = 1; length <= text.Length; length++)
        {
            DemoInput.SetText(input, text[..length]);
            Wake();
            // Several letters may fall on one frame.
            if (_writer!.Seconds < _typed + each * length) await AdvanceAsync(1d / _request.FramesPerSecond);
            if (length == 1) _typed = _writer.Seconds;
        }
        DemoInput.CommitText(input);
        Wake();
    }

    private double _typed;

    private async Task SelectAsync(FrameworkElement element, string? value)
    {
        if (element is TreeView tree)
        {
            var node = DemoInput.TreeItem(tree, value ?? "");
            node.BringIntoView();
            await MoveToAsync(node, header: true);
            await RippleAsync(() => node.IsSelected = true);
            return;
        }
        if (element is not Selector selector)
        {
            // An item or an option button selects itself.
            await MoveToAsync(element);
            await ClickAsync(element, twice: false);
            return;
        }
        int index = DemoInput.ItemIndex(selector, value ?? "");
        if (selector is ComboBox box)
        {
            await MoveToAsync(box);
            await RippleAsync(() => box.SetCurrentValue(ComboBox.IsDropDownOpenProperty, true));
            await AdvanceAsync(0.3);
        }
        if (DemoInput.Container(selector, index) is { IsVisible: true } container)
        {
            Wake();
            await AdvanceAsync(0.05);
            await MoveToAsync(container);
        }
        await RippleAsync(() => selector.SetCurrentValue(Selector.SelectedIndexProperty, index));
        if (selector is ComboBox opened)
        {
            opened.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
            Hover(null);
        }
    }

    private async Task SetAsync(object owner, PreviewDemoStep step, FrameworkElement? handle = null)
    {
        if (step.Property is not { Length: > 0 } property) throw new InvalidOperationException("Set needs the name of a property.");
        var setting = new DemoInput.Setting(owner, property, step.Value ?? "");
        if (setting.IsGradual)
        {
            await AdvanceAsync(0.8, progress =>
            {
                setting.Apply(progress * progress * (3 - 2 * progress));
                if (handle is not null && _targets.BoundsOf(handle) is { IsEmpty: false } bounds) _frames!.Pointer = new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2);
                Wake();
            });
        }
        setting.Apply(1);
        Wake();
    }

    private async Task ScrollAsync(FrameworkElement element, string? value)
    {
        var viewer = DemoInput.Scroller(element);
        await MoveToAsync(viewer);
        string text = (value ?? "end").Trim().TrimEnd('%');
        double share = text.Equals("end", StringComparison.OrdinalIgnoreCase) ? 1 : text.Equals("start", StringComparison.OrdinalIgnoreCase) ? 0
            : double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double percent) ? Math.Max(0, Math.Min(1, percent / 100))
            : throw new InvalidOperationException($"'{value}' is not start, end or a percentage.");
        double from = viewer.VerticalOffset, to = viewer.ScrollableHeight * share;
        await AdvanceAsync(1, progress =>
        {
            viewer.ScrollToVerticalOffset(from + (to - from) * progress * progress * (3 - 2 * progress));
            Wake();
        });
    }

    // ------------------------------------------------------------------ Frames

    /// <summary>Something was done to the view, so it may be changing: look at it again, in real time.</summary>
    private void Wake()
    {
        _settled = false;
        _unchanged = 0;
        _paceStart = _clock.Elapsed.TotalSeconds;
        _paceFrames = 0;
    }

    private async Task AdvanceAsync(double seconds, Action<double>? change = null)
    {
        int count = (int)Math.Round(Math.Max(0, seconds) * _request.FramesPerSecond);
        for (int frame = 1; frame <= count; frame++)
        {
            change?.Invoke((double)frame / count);
            try { await FrameAsync(); }
            catch (Exception exception) when (exception is not OperationCanceledException) { throw new RecordingException(exception); }
        }
    }

    /// <summary>The recording itself cannot go on, unlike a step that could not be done.</summary>
    private sealed class RecordingException(Exception reason) : Exception(reason.Message, reason);

    private async Task FrameAsync()
    {
        _cancel.Token.ThrowIfCancellationRequested();
        if (_writer!.Seconds > PreviewDemoRequest.MaximumDuration) throw new InvalidOperationException($"The video would be longer than {PreviewDemoRequest.MaximumDuration / 60} minutes.");
        bool changed = false;
        if (!_settled)
        {
            double wait = _paceStart + (double)++_paceFrames / _request.FramesPerSecond - _clock.Elapsed.TotalSeconds;
            if (wait > 0.002) await Task.Delay(TimeSpan.FromSeconds(wait));
            // Bindings, layout and animations of the view run before it is looked at.
            await Dispatcher.Yield(DispatcherPriority.Background);
            RequireSameView();
            changed = _frames!.Capture();
            _unchanged = changed ? 0 : _unchanged + 1;
            _settled = _unchanged >= _request.FramesPerSecond / 2 && _clock.Elapsed.TotalSeconds >= _watchUntil;
        }
        else if (_writer.Seconds % 0.5 < 0.02) await Dispatcher.Yield(DispatcherPriority.Background);
        string caption = CaptionAt(_writer.Seconds);
        if (caption != _drawnCaption) _overlayChanged = true;
        _frames!.Caption = _drawnCaption = caption;
        byte[]? pixels = changed || _overlayChanged ? _frames.Draw() : null;
        _overlayChanged = false;
        _writer.Write(pixels, NextSound());
        _status = _status with { Seconds = _writer.Seconds };
    }

    private void RequireSameView()
    {
        if (!ReferenceEquals(_scene.Viewport, _viewport)) throw new InvalidOperationException("The view was closed or drawn again during the recording.");
    }

    private string CaptionAt(double time)
    {
        if (_captions.Count == 0) return "";
        double at = (time - _captionStart) / Math.Max(0.1, _captionLength);
        foreach (var (text, from, to) in _captions)
            if (at >= from && at < to) return text;
        // The last line stays up until the step ends.
        return _captions[_captions.Count - 1].Text;
    }

    private short[]? NextSound()
    {
        if (_sound is null || _heard >= _sound.Length) return null;
        int count = _writer!.SamplesOfNextFrame;
        var part = new short[count];
        Array.Copy(_sound, _heard, part, 0, Math.Min(count, _sound.Length - _heard));
        _heard += count;
        return part;
    }

    // ------------------------------------------------------------------ Watching

    private async Task WatchAsync(DemoListener listener)
    {
        bool pressed = false;
        double pressedAt = 0;
        while (!_stop)
        {
            _cancel.Token.ThrowIfCancellationRequested();
            double now = _clock.Elapsed.TotalSeconds, due = _writer!.Seconds;
            if (due > PreviewDemoRequest.MaximumDuration) break;
            if (due > now)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(0.001, due - now)));
                continue;
            }
            await Dispatcher.Yield(DispatcherPriority.Background);
            RequireSameView();
            var pointer = Mouse.GetPosition(_viewport);
            bool inside = pointer.X >= 0 && pointer.Y >= 0 && pointer.X <= _viewport.ActualWidth && pointer.Y <= _viewport.ActualHeight;
            var place = inside || _targets.Popups().Any() ? pointer : (Point?)null;
            bool down = Mouse.LeftButton == MouseButtonState.Pressed;
            if (down && !pressed) pressedAt = now;
            pressed = down;
            double ripple = pressedAt > 0 && now - pressedAt < 0.4 ? Math.Max(0.01, (now - pressedAt) / 0.4) : 0;
            bool changed = _frames!.Capture() || place != _frames.Pointer || ripple != _frames.Ripple;
            _frames.Pointer = place;
            _frames.Ripple = ripple;
            _writer.Write(changed || due == 0 ? _frames.Draw() : null, null);
            // A frame that took too long is shown again for the time it took, so the video keeps the pace of what happened.
            while (_writer.Seconds + 1d / _request.FramesPerSecond < _clock.Elapsed.TotalSeconds) _writer.Write(null, null);
            _status = _status with { Seconds = _writer.Seconds, Step = listener.Steps(now).Count };
        }
    }
}
