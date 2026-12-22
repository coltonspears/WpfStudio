using System.Security.Cryptography;
using System.Text;
using System.Xml;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Contracts;
using WorkspaceDiagnostic = WpfStudio.Contracts.WorkspaceDiagnostic;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// Checks that need nothing but the markup: Grid cells outside their Grid, namespace aliases nobody uses, and, given a context,
/// what a screen reader or keyboard user cannot use. They wait for well-formed markup, because a half-typed tag moves every element after it.
/// </summary>
internal static class XamlInspections
{
    /// <summary>One thing found, before it is placed on a line.</summary>
    internal sealed record Finding(string Id, string Message, int Start, int Length, string Severity);

    public static IReadOnlyList<WorkspaceDiagnostic> Analyze(string path, string text, int maximumDiagnostics = 2001, CancellationToken token = default,
        XamlAccessibilityContext? accessibility = null)
    {
        if (!IsWellFormed(text, token)) return [];
        var elements = Read(text, token);
        SourceText? source = null;
        var diagnostics = new List<WorkspaceDiagnostic>();
        foreach (var finding in XamlGrid.Inspect(elements, token).Concat(XamlNamespaceAliases.Inspect(elements, text, token))
            .Concat(AppKeys.AppKeysInspection.Inspect(elements, text, token))
            .Concat(accessibility is null ? [] : XamlAccessibility.Inspect(elements, text, accessibility, token)).Take(maximumDiagnostics))
        {
            source ??= SourceText.From(text);
            var line = source.Lines.GetLinePosition(finding.Start);
            diagnostics.Add(new(finding.Id, finding.Message, finding.Severity, path, line.Line + 1, line.Character + 1, finding.Start, finding.Length));
        }
        return diagnostics;
    }

    public static IReadOnlyList<XamlCodeAction> GetCodeActions(string path, string text, int position, long version, CancellationToken token = default,
        XamlAccessibilityContext? accessibility = null)
    {
        if (!IsWellFormed(text, token)) return [];
        var elements = Read(text, token);
        return [.. XamlGrid.GetCodeActions(elements, path, text, position, version, token), .. XamlNamespaceAliases.GetCodeActions(elements, path, text, position, version, token),
            .. accessibility is null ? [] : XamlAccessibility.GetCodeActions(elements, path, text, position, version, accessibility, token)];
    }

    /// <summary>An action whose edits are only applied to exactly this text.</summary>
    internal static XamlCodeAction Action(string title, string path, string text, long version, IEnumerable<TextEdit> edits) =>
        new(title, new DocumentEdits(path, version, [.. edits.OrderBy(edit => edit.Start)], Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))));

    internal static bool IsWellFormed(string text, CancellationToken token)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read()) token.ThrowIfCancellationRequested();
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }

    internal static string NewLine(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>The whitespace a line starts with, when nothing else stands between it and <paramref name="position"/>; otherwise null.</summary>
    internal static string? IndentBefore(string text, int position)
    {
        int start = position;
        while (start > 0 && text[start - 1] is ' ' or '\t') start--;
        return start == 0 || text[start - 1] is '\n' or '\r' ? text[start..position] : null;
    }

    /// <summary>
    /// The edit that takes a piece of markup out. One that has its lines to itself takes them with it, so that no blank line is left.
    /// </summary>
    internal static TextEdit Removal(string text, int start, int end)
    {
        if (IndentBefore(text, start) is { } indent)
        {
            int after = end;
            while (after < text.Length && text[after] is ' ' or '\t') after++;
            if (after == text.Length) return new(start - indent.Length, after - start + indent.Length, "");
            if (text[after] is '\r' or '\n')
            {
                after += text[after] == '\r' && after + 1 < text.Length && text[after + 1] == '\n' ? 2 : 1;
                return new(start - indent.Length, after - start + indent.Length, "");
            }
        }
        return new(start, end - start, "");
    }

    /// <summary>The edit that takes an attribute out together with the whitespace before it.</summary>
    internal static TextEdit Removal(string text, XamlSyntax.Attribute attribute)
    {
        int start = attribute.NameStart, end = Math.Min(text.Length, attribute.ValueEnd + 1);
        while (start > 0 && char.IsWhiteSpace(text[start - 1])) start--;
        return new(start, end - start, "");
    }
}
