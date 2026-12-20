using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Profiling;

/// <summary>Runs a refresh at once, then at most once per interval while requests keep arriving (typing in a filter box),
/// always finishing with a refresh for the latest request. Continues on the caller's synchronization context.</summary>
internal sealed class RefreshThrottle(Action refresh, int intervalMilliseconds = 200, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly TimeSpan _interval = TimeSpan.FromMilliseconds(intervalMilliseconds);
    private long? _last;
    private bool _pending;

    public void Request()
    {
        if (_pending) return;
        if (_last is { } last)
        {
            var wait = _interval - _time.GetElapsedTime(last);
            if (wait > TimeSpan.Zero)
            {
                _pending = true;
                RunLaterAsync(wait).Forget();
                return;
            }
        }
        Run();
    }

    private async Task RunLaterAsync(TimeSpan wait)
    {
        await Task.Delay(wait, _time);
        _pending = false;
        Run();
    }

    private void Run()
    {
        _last = _time.GetTimestamp();
        refresh();
    }
}
