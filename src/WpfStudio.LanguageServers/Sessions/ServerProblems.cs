using Newtonsoft.Json.Linq;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.LanguageServers.Connection;
using WpfStudio.LanguageServers.Protocol;
using WpfStudio.LanguageServers.Texts;

namespace WpfStudio.LanguageServers.Sessions;

/// <summary>
/// The problems that a server has found.
/// </summary>
/// <param name="source">The server's name.</param>
/// <param name="services">Where they are shown.</param>
internal sealed class ServerProblems(string source, ServerServices services)
{
    private readonly Dictionary<string, IReadOnlyList<Found>> _files = new(StringComparer.OrdinalIgnoreCase);
    private bool _isDue;

    /// <summary>
    /// Takes over the problems of a file, in place of those it had.
    /// </summary>
    /// <param name="message">What the server says.</param>
    /// <param name="find">Finds the text of an open file.</param>
    public void Take(PublishedProblems message, Func<string, SentText?> find)
    {
        if (FileUri.PathOf(message.Uri) is not { } path)
        {
            return;
        }

        var lines = find(path)?.Lines;
        var found = new List<Found>();
        foreach (var raw in message.Diagnostics ?? [])
        {
            if (Json.Read<ProblemEntry>(raw) is { } entry)
            {
                found.Add(new Found(raw, entry.Range, ProblemOf(path, entry, lines)));
            }
        }

        _files[path] = found;
        ShowSoon();
    }

    /// <summary>
    /// The problems of a place, as the server wrote them.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="range">The place.</param>
    public IReadOnlyList<JObject> At(string path, CodeRange range) =>
    [
        .. (_files.GetValueOrDefault(path) ?? [])
            .Where(found => !IsBefore(found.Range.End, range.Start) && !IsBefore(range.End, found.Range.Start))
            .Select(found => found.Raw)
    ];

    /// <summary>
    /// Forgets everything, because the server is gone.
    /// </summary>
    public void Clear()
    {
        _files.Clear();
        ShowSoon();
    }

    // A server sends one message for each file, and all of them at once when it starts.
    private void ShowSoon()
    {
        if (_isDue)
        {
            return;
        }

        _isDue = true;
        services.Ui.Post(() =>
        {
            _isDue = false;
            services.Problems.Set(source, [.. _files.Values.SelectMany(file => file).Select(found => found.Problem)]);
        });
    }

    private static bool IsBefore(CodePosition first, CodePosition second) => first.Line < second.Line || first.Line == second.Line && first.Character < second.Character;

    private static IdeProblem ProblemOf(string path, ProblemEntry entry, TextLines? lines)
    {
        var start = lines?.OffsetAt(entry.Range.Start) ?? 0;

        return new IdeProblem(
            entry.Severity switch
            {
                null or 1 => ProblemSeverity.Error,
                2         => ProblemSeverity.Warning,
                _         => ProblemSeverity.Message
            },
            entry.Message)
        {
            Code = entry.Code is JValue code ? code.ToString() : "",
            File = path,
            Line = entry.Range.Start.Line + 1,
            Column = entry.Range.Start.Character + 1,
            Start = start,
            Length = lines is null ? 0 : Math.Max(1, lines.OffsetAt(entry.Range.End) - start),
            HelpLink = entry.CodeDescription?.Href
        };
    }

    private sealed record Found(JObject Raw, CodeRange Range, IdeProblem Problem);
}
