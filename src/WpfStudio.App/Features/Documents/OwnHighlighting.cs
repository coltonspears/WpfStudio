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

    /// <summary>
    /// The name of F#'s colours.
    /// </summary>
    public const string FSharp = "F#";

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

    /// <summary>
    /// A name after let is a function when something follows it, and a name after a module's is one of its functions.
    /// </summary>
    private const string FSharpDefinition = """
        <SyntaxDefinition name="F#" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" />
          <Color name="String" />
          <Color name="Directive" />
          <Color name="Keyword" />
          <Color name="Attribute" />
          <Color name="Function" />
          <Color name="Type" />
          <Color name="Number" />
          <RuleSet>
            <Span color="Comment" begin="//" />
            <Span color="Comment" multiline="true" begin="\(\*(?!\))" end="\*\)" />
            <Span color="String" multiline="true" begin="\$*&quot;&quot;&quot;" end="&quot;&quot;&quot;" />
            <Span color="String" multiline="true" begin="(@\$?|\$@)&quot;" end="&quot;(?!&quot;)">
              <RuleSet><Span begin="&quot;&quot;" end="" /></RuleSet>
            </Span>
            <Span color="String" multiline="true" begin="\$?&quot;" end="&quot;B?">
              <RuleSet><Span begin="\\" end="." /></RuleSet>
            </Span>
            <Rule color="String">(?&lt;![\w'])'(\\[^']+|[^'\\])'B?</Rule>
            <Span color="Attribute" begin="\[&lt;" end="&gt;\]" />
            <Rule color="Directive">^\s*\#\w+</Rule>
            <Rule color="Keyword">\b(abstract|and|as|assert|base|begin|class|default|delegate|do|done|downcast|downto|elif|else|end|exception|extern|false|finally|fixed|for|fun|function|global|if|in|inherit|inline|interface|internal|lazy|let|match|member|module|mutable|namespace|new|not|null|of|open|or|override|private|public|rec|return|select|static|struct|then|to|true|try|type|upcast|use|val|void|when|while|with|yield)\b!?</Rule>
            <Rule color="Keyword">\b(async|seq|task|query)(?=\s*\{)</Rule>
            <Rule color="Type">\b(bigint|bool|byte|char|decimal|double|exn|float|float32|int|int16|int64|nativeint|obj|sbyte|single|string|uint|uint16|uint32|uint64|unit)\b</Rule>
            <Rule color="Type">(?&lt;![\w'])'[A-Za-z]\w*(?!')</Rule>
            <Rule color="Type">(?&lt;=(\btype\s+|:\s*))[A-Z]\w*</Rule>
            <Rule color="Function">(?&lt;=\blet\s+((rec|inline|private|internal)\s+)*)[a-z_][\w']*(?=\s+[\w(])</Rule>
            <Rule color="Function">(?&lt;=\b[A-Z]\w*\.)[a-z][\w']*</Rule>
            <Rule color="Number">\b(0[xX][0-9a-fA-F_]+|0[bB][01_]+|0[oO][0-7_]+|\d[\d_]*(\.\d[\d_]*)?([eE][+\-]?\d+)?)[a-zA-Z]*</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private static readonly Dictionary<string, Lazy<IHighlightingDefinition>> Definitions = new()
    {
        [Solution] = new(() => Load(SolutionDefinition)),
        [IntermediateLanguage] = new(() => Load(IntermediateLanguageDefinition)),
        [FSharp] = new(() => Load(FSharpDefinition)),
    };

    public static IHighlightingDefinition? For(string name) => Definitions.GetValueOrDefault(name)?.Value;

    private static IHighlightingDefinition Load(string definition)
    {
        using var xml = XmlReader.Create(new StringReader(definition));
        return HighlightingLoader.Load(xml, HighlightingManager.Instance);
    }
}
