using System.Globalization;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// One message of a server stream, as it arrived.
/// </summary>
public sealed class GrpcStreamEntry(int number, DateTime at, string json, int bytes)
{
    /// <summary>
    /// The message's place in the stream, from one.
    /// </summary>
    public int Number { get; } = number;

    /// <summary>
    /// When it arrived, to the millisecond.
    /// </summary>
    public string Time { get; } = at.ToString("HH:mm:ss.fff", CultureInfo.CurrentCulture);

    /// <summary>
    /// The message as JSON.
    /// </summary>
    public string Json { get; } = json;

    /// <summary>
    /// The line above the message: its number, time and size.
    /// </summary>
    public string Heading =>
        $"#{Number.ToString(CultureInfo.CurrentCulture)} · {Time} · {ApiResponseViewModel.FormatSize(bytes)}";
}
