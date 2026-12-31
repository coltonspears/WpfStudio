using System.Text.Json;

namespace WpfStudio.Core.Agents.History;

/// <summary>
/// The lines at the start and at the end of a conversation's file. In a short file both are all of them.
/// </summary>
internal sealed record JsonEdges(IReadOnlyList<JsonElement> Head, IReadOnlyList<JsonElement> Tail)
{
    /// <summary>
    /// The last text at <paramref name="path"/>: what was written later replaces what was written before.
    /// </summary>
    public string? Last(params string[] path) => Tail
        .Reverse()
        .Concat(Head.Reverse())
        .Select(line => line.Text(path))
        .FirstOrDefault(text => text is not null);

    /// <summary>
    /// The first time at <paramref name="path"/>.
    /// </summary>
    public DateTimeOffset? FirstTime(params string[] path) => Head
        .Concat(Tail)
        .Select(line => line.Time(path))
        .FirstOrDefault(time => time is not null);

    /// <summary>
    /// The last time at <paramref name="path"/>.
    /// </summary>
    public DateTimeOffset? LastTime(params string[] path) => Tail
        .Reverse()
        .Select(line => line.Time(path))
        .FirstOrDefault(time => time is not null);
}
