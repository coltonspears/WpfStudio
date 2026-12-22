using System.IO;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace WpfStudio.App.Features.Documents;

/// <summary>
/// Syntax colours for .sln files, which the editor library does not describe. Identifiers (GUIDs) stand back, so the
/// project names, paths and configurations that people look for stand out.
/// </summary>
internal static class SolutionHighlighting
{
    public const string Name = "Solution";

    private const string Definition = """
        <SyntaxDefinition name="Solution" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" /><Color name="Keyword" /><Color name="Section" /><Color name="Name" /><Color name="Identifier" /><Color name="Setting" /><Color name="Version" />
          <RuleSet>
            <Span color="Comment" begin="^\s*\#" />
            <Span color="Name">
              <Begin>"</Begin><End>"</End>
              <RuleSet><Rule color="Identifier">\{[0-9A-Fa-f\-]{36}\}</Rule></RuleSet>
            </Span>
            <Rule color="Identifier">\{[0-9A-Fa-f\-]{36}\}</Rule>
            <Rule color="Keyword">^\s*(Project|EndProject|Global|EndGlobal|GlobalSection|EndGlobalSection|ProjectSection|EndProjectSection)\b</Rule>
            <Rule color="Section">\b(preSolution|postSolution|preProject|postProject)\b</Rule>
            <Rule color="Section">(?&lt;=Section\()\w+(?=\))</Rule>
            <Rule color="Version">(?&lt;==\s*|Version\s+)\d+(\.\d+)+\b</Rule>
            <Rule color="Setting">^\s*\w+(?=\s*=)</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private static readonly Lazy<IHighlightingDefinition> Loaded = new(() =>
    {
        using var xml = XmlReader.Create(new StringReader(Definition));
        return HighlightingLoader.Load(xml, HighlightingManager.Instance);
    });

    public static IHighlightingDefinition Instance => Loaded.Value;
}
