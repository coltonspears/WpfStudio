namespace WpfStudio.App.Features.Api;

/// <summary>
/// Shows what happened in the status line of the panel that a part belongs to.
/// </summary>
public interface IStatusReporter
{
    /// <summary>
    /// Replaces the status line with <paramref name="status"/>.
    /// </summary>
    void Report(string status);
}
