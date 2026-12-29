using System.IO;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace WpfStudio.App.Features.Documents;

/// <summary>Syntax colours for the languages the editor library does not describe.</summary>
internal static class OwnHighlighting
{
    public const string Solution = "Solution";
    public const string IntermediateLanguage = "IL";

    /// <summary>Identifiers (GUIDs) stand back, so the project names, paths and configurations that people look for stand out.</summary>
    private const string SolutionDefinition = """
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

    /// <summary>An instruction is the word after its label; what is in brackets before a name is the assembly it is from.</summary>
    private const string IntermediateLanguageDefinition = """
        <SyntaxDefinition name="IL" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" /><Color name="String" /><Color name="Keyword" /><Color name="Instruction" /><Color name="Label" /><Color name="Assembly" /><Color name="Number" /><Color name="Type" />
          <RuleSet>
            <Span color="Comment" begin="//" />
            <Span color="String"><Begin>"</Begin><End>"</End><RuleSet><Span begin="\\" end="." /></RuleSet></Span>
            <Rule color="Instruction">(?&lt;=^\s*IL_[0-9a-f]+:\s*)[a-z][\w.]*</Rule>
            <Rule color="Label">\bIL_[0-9a-f]+\b:?</Rule>
            <Rule color="Assembly">\[[A-Za-z][\w.]*\]</Rule>
            <Rule color="Keyword">(?&lt;!\S)\.(class|method|field|property|event|custom|get|set|addon|removeon|try|locals|maxstack|entrypoint|override|param|pack|size|other|fire)\b</Rule>
            <Rule color="Keyword">\b(public|private|assembly|family|famorassem|famandassem|nested|static|instance|virtual|abstract|final|sealed|hidebysig|specialname|rtspecialname|newslot|initonly|literal|cil|managed|auto|ansi|sequential|explicit|beforefieldinit|extends|implements|init|catch|finally|fault|filter|handler|class|valuetype|void|object|string|bool|char|int8|int16|int32|int64|uint8|uint16|uint32|uint64|float32|float64|native|int|modreq|modopt|interface|strict|aggressiveinlining|noinlining)\b</Rule>
            <Rule color="Type">\b[A-Za-z_][\w.`]*(?=::)</Rule>
            <Rule color="Number">\b(0x[0-9a-fA-F]+|\d+(\.\d+)?)\b</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private static readonly Dictionary<string, Lazy<IHighlightingDefinition>> Definitions = new()
    {
        [Solution] = new(() => Load(SolutionDefinition)),
        [IntermediateLanguage] = new(() => Load(IntermediateLanguageDefinition)),
    };

    public static IHighlightingDefinition? For(string name) => Definitions.GetValueOrDefault(name)?.Value;

    private static IHighlightingDefinition Load(string definition)
    {
        using var xml = XmlReader.Create(new StringReader(definition));
        return HighlightingLoader.Load(xml, HighlightingManager.Instance);
    }
}
