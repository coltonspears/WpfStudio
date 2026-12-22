using System.ComponentModel;
using System.Text.RegularExpressions;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace WpfStudio.Mcp.Tools;

/// <param name="Include">Globs of the files to search, such as <c>*.cs, *.xaml</c>; null for the usual source files.</param>
/// <param name="Exclude">Globs of the files to leave out, such as <c>**/Generated/**</c>.</param>
public sealed record StudioTextQuery(string Query, bool Regex, bool MatchCase, bool WholeWord, string? Include, string? Exclude);

/// <summary>A line that matches. Column is 1-based, at its first match; <paramref name="Matches"/> counts every match on the line.</summary>
public sealed record StudioTextMatch(string Path, int Line, int Column, int Length, int Matches, string Text);

/// <param name="Lines">Matching lines, in file order, up to the IDE's limit.</param>
/// <param name="LimitReached">The search stopped at the IDE's limit of lines; there may be more.</param>
/// <param name="Skipped">Files passed over: too large, binary or unreadable, in words.</param>
public sealed record StudioTextSearch(IReadOnlyList<StudioTextMatch> Lines, int FilesSearched, bool LimitReached, string? Skipped = null);

/// <summary>Find in workspace, as the IDE's Search pane runs it. Every member may be called from any thread.</summary>
public interface ISearchHost
{
    /// <exception cref="InvalidOperationException">No workspace is open, or a glob cannot be read; the message says which.</exception>
    Task<StudioTextSearch> SearchAsync(StudioTextQuery query, CancellationToken cancellationToken);
}

/// <param name="Text">The line, trimmed and cut to 300 characters.</param>
public sealed record TextMatchRow(string Path, int Line, int Column, int Matches, string Text);

/// <param name="Total">Matching lines found, of which <paramref name="Results"/> is one page.</param>
/// <param name="Files">Files with a match.</param>
public sealed record TextSearchResult(int Total, int Matches, int Files, int FilesSearched, IReadOnlyList<TextMatchRow> Results, int? NextOffset = null, bool LimitReached = false, string? Note = null);

/// <summary>Searching the text of the workspace's files the way the IDE's Find in workspace does.</summary>
public sealed class SearchToolProvider(ISearchHost host) : IMcpToolProvider
{
    public string Id => "search";
    public string Title => "Find in workspace";
    public string Summary => "Search the text of the workspace's files as Find in workspace does: plain text or a regular expression, case, whole word, include and exclude globs.";
    public string? Instructions => null;

    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new SearchTools(host));
}

internal sealed class SearchTools(ISearchHost host)
{
    [McpServerTool(Name = "search_text", Title = "Find in workspace", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Searches the text of the open workspace's files with the IDE's own Find in workspace: the editor's text for open files, unsaved edits included, and the files on disk otherwise; never bin or obj. Without include it searches the usual source files (.cs, .xaml, .json, .xml, .sql, .csproj, .props, .targets, .md). Returns each matching line with file, line, column of its first match and the line's text, in pages; the search stops after 2,000 lines, and limitReached says when it did. For a symbol, code_references is exact where text search guesses. It does not change the Search pane the user sees.")]
    public async Task<TextSearchResult> Search(
        [Description("The text to find, or a .NET regular expression when regex is true.")] string query,
        [Description("Treat query as a .NET regular expression.")] bool regex = false,
        [Description("Match upper and lower case exactly.")] bool matchCase = false,
        [Description("Match whole words only.")] bool wholeWord = false,
        [Description("Search only files matching these globs, separated by commas or semicolons, such as *.cs, *.xaml or src/**/*.cs.")] string? include = null,
        [Description("Leave out files matching these globs, such as **/Generated/** or *.g.cs.")] string? exclude = null,
        [Description("Skip this many matching lines; use nextOffset from the previous page.")] int offset = 0,
        [Description("At most this many matching lines, 1 to 500.")] int limit = 100,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query)) throw new McpException("Give the text to search for.");
        if (query.Length > 1000) throw new McpException("The query is too long; search for at most 1,000 characters.");
        if (regex)
        {
            try
            {
                _ = new Regex(query, RegexOptions.None, TimeSpan.FromSeconds(1));
            }
            catch (ArgumentException ex)
            {
                throw new McpException($"'{query}' is not a valid .NET regular expression: {ex.Message}");
            }
        }
        var found = await host.SearchAsync(new(query, regex, matchCase, wholeWord, Empty(include), Empty(exclude)), cancellationToken).ConfigureAwait(false);
        var (page, next) = ToolInput.Page(found.Lines, offset, limit, 500);
        int files = found.Lines.Select(l => l.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        string? note = found.Lines.Count == 0 ? $"No match in {found.FilesSearched:N0} files." + (include is null ? " Without include only the usual source files are searched; include *.* searches every file." : "")
            : found.LimitReached ? "The search stopped at 2,000 matching lines. Narrow it with include, exclude or a more precise query to see the rest." : null;
        if (found.Skipped is { Length: > 0 } skipped) note = (note is null ? "" : note + " ") + "Skipped " + skipped + ".";
        return new(found.Lines.Count, found.Lines.Sum(l => l.Matches), files, found.FilesSearched,
            [.. page.Select(l => new TextMatchRow(l.Path, l.Line, l.Column, l.Matches, ToolInput.Clip(l.Text.Trim(), 300) ?? ""))], next, found.LimitReached, note);
    }

    private static string? Empty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
