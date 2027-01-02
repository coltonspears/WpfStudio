using System.Globalization;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.TableManager;
using WpfStudio.Extensibility.Ide.Problems;

namespace WpfStudio.Extensions.Host.Tables;

/// <summary>
/// Turns the entries of tables into problems.
/// </summary>
internal static class EntryReader
{
    /// <summary>
    /// Reads an entry.
    /// </summary>
    /// <param name="values">The entry's values.</param>
    /// <returns>The problem, or null when the entry says nothing.</returns>
    public static IdeProblem? Read(EntryValue values)
    {
        var text = Text(values, nameof(StandardTableKeyNames.Text)) ?? Text(values, nameof(StandardTableKeyNames.FullText));

        // An extension counts lines and columns from 0.
        return text is null ? null : new IdeProblem(SeverityOf(Find(values, nameof(StandardTableKeyNames.ErrorSeverity))), text)
        {
            Code = Text(values, nameof(StandardTableKeyNames.ErrorCode)) ?? "",
            File = Text(values, nameof(StandardTableKeyNames.DocumentName)),
            Line = (Number(values, nameof(StandardTableKeyNames.Line)) + 1) ?? 0,
            Column = (Number(values, nameof(StandardTableKeyNames.Column)) + 1) ?? 0,
            Project = Text(values, nameof(StandardTableKeyNames.ProjectName)),
            HelpLink = Text(values, nameof(StandardTableKeyNames.HelpLink))
        };
    }

    // The names are constants in the extension's own code, and their values aren't documented. So both likely ways to write them are tried.
    private static object? Find(EntryValue values, string name) =>
        values(name.ToLowerInvariant(), out var value) || values(name, out value) ? value : null;

    private static string? Text(EntryValue values, string name) => Find(values, name)?.ToString() is { Length: > 0 } text ? text : null;

    private static int? Number(EntryValue values, string name) => Find(values, name) is IConvertible number and not string
        ? number.ToInt32(CultureInfo.InvariantCulture)
        : null;

    private static ProblemSeverity SeverityOf(object? value) => value switch
    {
        __VSERRORCATEGORY.EC_ERROR   => ProblemSeverity.Error,
        __VSERRORCATEGORY.EC_MESSAGE => ProblemSeverity.Message,
        _                            => ProblemSeverity.Warning
    };
}
