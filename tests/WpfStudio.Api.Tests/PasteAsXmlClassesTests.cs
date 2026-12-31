using System.Reflection;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Core.Text.PasteAs;

namespace WpfStudio.Api.Tests;

/// <summary>The classes made for an XML sample, compiled and put to use: XmlSerializer has to read the sample and write it back.</summary>
public sealed class PasteAsXmlClassesTests
{
    [Fact]
    public void ASampleIsReadAndWrittenBackWhole()
    {
        var code = RoundTrip("""
            <order id="7" placed="2026-12-29T08:30:00Z" express="true">
              <customer-name>Ada</customer-name>
              <lines>
                <line sku="007" quantity="2"><price>9.50</price></line>
                <line sku="A1" quantity="1"><price>12</price><note>Gift</note></line>
              </lines>
              <tag>new</tag>
              <tag>paid</tag>
              <weight unit="kg">1.25</weight>
              <order-line>same name as a class</order-line>
            </order>
            """);
        Assert.Contains("[XmlRoot(\"order\")]\npublic class Order", code, StringComparison.Ordinal);
        Assert.Contains("public int Id { get; set; }", code, StringComparison.Ordinal);
        Assert.Contains("public DateTime Placed { get; set; }", code, StringComparison.Ordinal);
        // An element that only repeats another is a list, not a class; 007 is not a number; 9.50 and 12 are one type.
        Assert.Contains("[XmlArray(\"lines\")]\n    [XmlArrayItem(\"line\")]\n    public List<Line> Lines { get; set; } = new();", code, StringComparison.Ordinal);
        Assert.DoesNotContain("class Lines", code, StringComparison.Ordinal);
        Assert.Contains("public string Sku", code, StringComparison.Ordinal);
        Assert.Contains("public decimal Price", code, StringComparison.Ordinal);
        Assert.Contains("public string? Note { get; set; }", code, StringComparison.Ordinal);
        Assert.Contains("public List<string> Tag", code, StringComparison.Ordinal);
        Assert.Contains("[XmlText]\n    public decimal Value", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<feed xmlns=\"urn:a\" xmlns:x=\"urn:b\"><title x:lang=\"en\">T</title><x:link href=\"h\"/><entry><id>1</id></entry><entry><id>2</id><x:link href=\"i\"/></entry></feed>")]
    [InlineData("<groups><group><item>1</item><item>2</item></group><group><item>3</item></group></groups>")]
    [InlineData("<a><a>inner</a></a>")]
    [InlineData("<shop><stock count=\"3\"/><stock/><open>true</open></shop>")]
    [InlineData("<p>Some <b>bold</b><i at=\"1\">x</i></p>")]
    public void NamespacesNestingAndMissingValuesSurvive(string xml) => RoundTrip(xml);

    [Fact]
    public void WhatHasNoClassesIsRefused()
    {
        Assert.StartsWith("The clipboard does not hold XML", PasteAsXmlClasses.Generate("{ \"a\": 1 }").Refusal, StringComparison.Ordinal);
        Assert.StartsWith("The clipboard holds no XML", PasteAsXmlClasses.Generate("  ").Refusal, StringComparison.Ordinal);
        Assert.StartsWith("The XML on the clipboard is a single value", PasteAsXmlClasses.Generate("<a>1</a>").Refusal, StringComparison.Ordinal);
    }

    private static string RoundTrip(string xml)
    {
        var (code, usings, refusal) = PasteAsXmlClasses.Generate(xml);
        Assert.Null(refusal);
        var source = "#nullable enable\n" + string.Concat(usings.Select(name => $"using {name};\n")) + code;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Where(File.Exists).Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create("Xml" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(source)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assembly = new MemoryStream();
        var problems = compilation.Emit(assembly).Diagnostics.Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning).ToArray();
        Assert.True(problems.Length == 0, string.Join("\n", problems.Select(problem => problem.ToString())) + "\n\n" + source);

        var root = Assembly.Load(assembly.ToArray()).GetTypes().Single(type => type.GetCustomAttribute<XmlRootAttribute>() is not null);
        var serializer = new XmlSerializer(root);
        using var input = XmlReader.Create(new StringReader(xml));
        var value = serializer.Deserialize(input);
        using var output = new StringWriter();
        serializer.Serialize(output, value);
        Assert.Equal(Plain(XElement.Parse(xml)), Plain(XElement.Parse(output.ToString())));
        return code!;
    }

    // Names with their namespaces, attributes in order of name and trimmed text: all that a sample says.
    private static string Plain(XElement element) =>
        $"<{element.Name}{string.Concat(element.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).OrderBy(attribute => attribute.Name.ToString(), StringComparer.Ordinal).Select(attribute => $" {attribute.Name}={attribute.Value}"))}>"
        + string.Concat(element.Nodes().OfType<XText>().Select(text => text.Value.Trim())) + string.Concat(element.Elements().OrderBy(child => child.Name.ToString(), StringComparer.Ordinal).Select(Plain)) + "</>";
}
