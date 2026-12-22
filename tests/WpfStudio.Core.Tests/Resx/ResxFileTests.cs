using System.Text;
using WpfStudio.Core.Resx;
using WpfStudio.Core.Text;

namespace WpfStudio.Core.Tests.Resx;

public sealed class ResxFileTests
{
    /// <summary>Shaped like a file Visual Studio writes, with the things hand edits add: comments, CDATA, entities, a typed entry and a linked file.</summary>
    internal static string Sample(string newLine = "\r\n") => string.Join(newLine,
    [
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>",
        "<root>",
        "  <!-- ",
        "    Microsoft ResX Schema ",
        "    <data name=\"NotAnEntry\"><value>inside a comment</value></data>",
        "    -->",
        "  <xsd:schema id=\"root\" xmlns=\"\" xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\" xmlns:msdata=\"urn:schemas-microsoft-com:xml-msdata\">",
        "    <xsd:element name=\"root\" msdata:IsDataSet=\"true\">",
        "      <xsd:complexType><xsd:choice maxOccurs=\"unbounded\"><xsd:element name=\"data\" /></xsd:choice></xsd:complexType>",
        "    </xsd:element>",
        "  </xsd:schema>",
        "  <resheader name=\"resmimetype\">",
        "    <value>text/microsoft-resx</value>",
        "  </resheader>",
        "  <resheader name=\"version\">",
        "    <value>2.0</value>",
        "  </resheader>",
        "  <assembly alias=\"System.Windows.Forms\" name=\"System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089\" />",
        "  <data name=\"Greeting\" xml:space=\"preserve\">",
        "    <value>Hello &amp; &lt;welcome&gt;</value>",
        "    <comment>Shown on the start page</comment>",
        "  </data>",
        "  <data name=\"Farewell\" xml:space=\"preserve\">",
        "    <value>Bye",
        "now</value>",
        "  </data>",
        "  <!-- A hand-written note between entries -->",
        "  <data name=\"Script\" xml:space=\"preserve\">",
        "    <value><![CDATA[if (a < b && c) { }]]></value>",
        "  </data>",
        "  <data name=\"Logo\" type=\"System.Resources.ResXFileRef, System.Windows.Forms\">",
        "    <value>..\\Resources\\logo.png;System.Drawing.Bitmap, System.Drawing, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b03f5f7f11d50a3a</value>",
        "  </data>",
        "  <data name=\"Margin\" type=\"System.Int32, mscorlib\">",
        "    <value>12</value>",
        "  </data>",
        "  <data name=\"Tab\" xml:space=\"preserve\">",
        "    <value>a&#x9;b&#xD;</value>",
        "  </data>",
        "</root>",
    ]);

    [Fact]
    public void ReadsEntriesAndDecodesTheirText()
    {
        var file = ResxFile.Parse(Sample());
        Assert.Equal(["Greeting", "Farewell", "Script", "Logo", "Margin", "Tab"], file.Entries.Select(entry => entry.Name));
        Assert.Equal("Hello & <welcome>", file.Find("Greeting")!.Value);
        Assert.Equal("Shown on the start page", file.Find("Greeting")!.Comment);
        Assert.Equal("Bye\nnow", file.Find("Farewell")!.Value);
        Assert.Equal("if (a < b && c) { }", file.Find("Script")!.Value);
        Assert.Equal("a\tb\r", file.Find("Tab")!.Value);
        Assert.Equal("\r\n", file.NewLine);
    }

    [Fact]
    public void TellsStringsFromTypedAndLinkedEntries()
    {
        var file = ResxFile.Parse(Sample());
        Assert.True(file.Find("Greeting")!.IsString);
        var logo = file.Find("Logo")!;
        Assert.False(logo.IsString);
        Assert.True(logo.IsFileReference);
        Assert.Equal("System.Drawing.Bitmap", logo.TypeName);
        Assert.Contains("logo.png", logo.Description);
        Assert.Equal("System.Int32", file.Find("Margin")!.TypeName);
        Assert.False(file.Find("Margin")!.IsString);
    }

    [Fact]
    public void RejectsTextThatIsNotAResxWithTheLine()
    {
        var error = Assert.Throws<FormatException>(() => ResxFile.Parse("<root>\n  <data name=\"A\">\n    <value>x</value>\n</root>"));
        Assert.Contains("line", error.Message);
        Assert.Null(ResxFile.TryParse("<other />", out var reason));
        Assert.NotNull(reason);
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\n")]
    public void SettingAValueChangesOnlyItsText(string newLine)
    {
        var text = Sample(newLine);
        var file = ResxFile.Parse(text);
        var edited = ResxEdits.SetValue(file, "Greeting", "Hi & bye");
        var start = file.Find("Greeting")!.ValueContent!.Value.Start;
        Assert.Equal(text[..start], edited[..start]);
        Assert.Equal(text[file.Find("Greeting")!.ValueContent!.Value.End..], edited[(start + "Hi &amp; bye".Length)..]);
        Assert.Equal("Hi & bye", ResxFile.Parse(edited).Find("Greeting")!.Value);
    }

    [Theory]
    [InlineData("a < b & c > d")]
    [InlineData("first\nsecond\nthird")]
    [InlineData("first\r\nsecond")]
    [InlineData("  spaced  ")]
    [InlineData("")]
    [InlineData("quotes \" and ' apostrophes")]
    public void ValuesRoundTrip(string value)
    {
        foreach (var newLine in new[] { "\r\n", "\n" })
        {
            var file = ResxFile.Parse(Sample(newLine));
            var edited = ResxFile.Parse(ResxEdits.SetValue(file, "Script", value));
            Assert.Equal(value, edited.Find("Script")!.Value);
            var added = ResxFile.Parse(ResxEdits.Add(file, "New", value, "note"));
            Assert.Equal(value, added.Find("New")!.Value);
        }
    }

    [Fact]
    public void MultiLineValuesUseTheFileLineBreaks()
    {
        var lf = ResxEdits.SetValue(ResxFile.Parse(Sample("\n")), "Greeting", "one\ntwo");
        Assert.Contains("<value>one\ntwo</value>", lf);
        Assert.DoesNotContain("\r", lf);
        var crlf = ResxEdits.SetValue(ResxFile.Parse(Sample()), "Greeting", "one\ntwo");
        Assert.Contains("<value>one\r\ntwo</value>", crlf);
    }

    [Theory]
    [InlineData("one\r\ntwo", "one&#xD;\r\ntwo")]
    [InlineData("one\rtwo", "one&#xD;two")]
    [InlineData("one\ntwo\r", "one\r\ntwo&#xD;")]
    public void CarriageReturnsAreWrittenAsReferencesSoAParserReadsTheSameString(string value, string written)
    {
        var text = ResxEdits.Add(ResxFile.Parse(Sample()), "Protocol", value);
        Assert.Contains($"<value>{written}</value>", text);
        Assert.Equal(value, ResxFile.Parse(text).Find("Protocol")!.Value);
        // A standard XML parser, as the build's reader uses, gives back the same string.
        var document = System.Xml.Linq.XDocument.Parse(text);
        Assert.Equal(value, document.Root!.Elements("data").Single(data => (string?)data.Attribute("name") == "Protocol").Element("value")!.Value);
    }

    [Fact]
    public void AValueWithCarriageReturnsSurvivesEditsOfOtherEntries()
    {
        var text = ResxEdits.Add(ResxFile.Parse(Sample()), "Protocol", "HELO\r\nQUIT\r\n");
        var entry = ResxFile.Parse(text).Find("Protocol")!;
        var element = text.Substring(entry.Element.Start, entry.Element.Length);
        foreach (var edited in new[]
        {
            ResxEdits.SetValue(ResxFile.Parse(text), "Greeting", "Hi"),
            ResxEdits.SetComment(ResxFile.Parse(text), "Greeting", "Shown first"),
            ResxEdits.Add(ResxFile.Parse(text), "Later", "x"),
            ResxEdits.Rename(ResxFile.Parse(text), "Greeting", "Welcome"),
        })
        {
            var after = ResxFile.Parse(edited).Find("Protocol")!;
            Assert.Equal("HELO\r\nQUIT\r\n", after.Value);
            Assert.Equal(element, edited.Substring(after.Element.Start, after.Element.Length));
        }
    }

    [Fact]
    public void AValueThatNeedsItsSpacesGetsPreserveSpace()
    {
        var text = "<root>\n  <data name=\"A\">\n    <value>x</value>\n  </data>\n</root>\n";
        var edited = ResxEdits.SetValue(ResxFile.Parse(text), "A", " padded ");
        Assert.Equal("<root>\n  <data name=\"A\" xml:space=\"preserve\">\n    <value> padded </value>\n  </data>\n</root>\n", edited);
        // A plain value leaves the element alone.
        Assert.Equal(text.Replace(">x<", ">y<"), ResxEdits.SetValue(ResxFile.Parse(text), "A", "y"));
    }

    [Fact]
    public void AnEmptyValueElementIsFilledIn()
    {
        var text = "<root>\n  <data name=\"A\" xml:space=\"preserve\">\n    <value />\n  </data>\n</root>\n";
        Assert.Equal(text.Replace("<value />", "<value>v</value>"), ResxEdits.SetValue(ResxFile.Parse(text), "A", "v"));
    }

    [Fact]
    public void AddingAnEntryAppendsItIndentedLikeTheOthers()
    {
        var text = Sample();
        var edited = ResxEdits.Add(ResxFile.Parse(text), "Title", "Main window", "The caption");
        var expected = text.Replace("  </data>\r\n</root>", "  </data>\r\n  <data name=\"Title\" xml:space=\"preserve\">\r\n    <value>Main window</value>\r\n    <comment>The caption</comment>\r\n  </data>\r\n</root>");
        Assert.Equal(expected, edited);
    }

    [Fact]
    public void AddingToAFileWithoutEntriesPutsItBeforeTheRootEnd()
    {
        var text = "<root>\n\t<resheader name=\"version\">\n\t\t<value>2.0</value>\n\t</resheader>\n</root>";
        var edited = ResxEdits.Add(ResxFile.Parse(text), "A", "a");
        Assert.Equal("<root>\n\t<resheader name=\"version\">\n\t\t<value>2.0</value>\n\t</resheader>\n\t<data name=\"A\" xml:space=\"preserve\">\n\t\t<value>a</value>\n\t</data>\n</root>", edited);
    }

    [Theory]
    [InlineData("<root />", "<root>\r\n  <data name=\"A\" xml:space=\"preserve\">\r\n    <value>a</value>\r\n  </data>\r\n</root>")]
    [InlineData("<?xml version=\"1.0\"?>\n<root/>\n", "<?xml version=\"1.0\"?>\n<root>\n  <data name=\"A\" xml:space=\"preserve\">\n    <value>a</value>\n  </data>\n</root>\n")]
    public void AddingToASelfClosingRootOpensIt(string text, string expected)
    {
        var edited = ResxEdits.Add(ResxFile.Parse(text), "A", "a");
        Assert.Equal(expected, edited);
        Assert.Equal("a", ResxFile.Parse(edited).Find("A")!.Value);
        System.Xml.Linq.XDocument.Parse(edited);
    }

    [Fact]
    public void AnEmptyRootThatIsNotSelfClosingIsNotMistakenForOne()
    {
        Assert.Equal("<root><x/>\n  <data name=\"A\" xml:space=\"preserve\">\n    <value>a</value>\n  </data>\n</root>",
            ResxEdits.Add(ResxFile.Parse("<root><x/></root>"), "A", "a").Replace("\r\n", "\n"));
    }

    [Fact]
    public void RemovingAnEntryTakesItsLinesAndNothingElse()
    {
        var text = Sample();
        var edited = ResxEdits.Remove(ResxFile.Parse(text), "Farewell");
        Assert.Equal(text.Replace("  <data name=\"Farewell\" xml:space=\"preserve\">\r\n    <value>Bye\r\nnow</value>\r\n  </data>\r\n", ""), edited);
        Assert.Null(ResxFile.Parse(edited).Find("Farewell"));
    }

    [Fact]
    public void RenamingChangesOnlyTheName()
    {
        var text = Sample();
        var edited = ResxEdits.Rename(ResxFile.Parse(text), "Greeting", "Welcome");
        Assert.Equal(text.Replace("name=\"Greeting\"", "name=\"Welcome\""), edited);
        Assert.Throws<ArgumentException>(() => ResxEdits.Rename(ResxFile.Parse(text), "Greeting", "Farewell"));
    }

    [Fact]
    public void DuplicatingCopiesTheEntryBelowItself()
    {
        var text = Sample();
        var edited = ResxFile.Parse(ResxEdits.Duplicate(ResxFile.Parse(text), "Logo", "Logo_Copy"));
        Assert.Equal(["Greeting", "Farewell", "Script", "Logo", "Logo_Copy", "Margin", "Tab"], edited.Entries.Select(entry => entry.Name));
        Assert.Equal(edited.Find("Logo")!.Value, edited.Find("Logo_Copy")!.Value);
        Assert.Equal(edited.Find("Logo")!.Type, edited.Find("Logo_Copy")!.Type);
    }

    [Fact]
    public void CommentsAreAddedChangedAndRemoved()
    {
        var text = Sample();
        var added = ResxEdits.SetComment(ResxFile.Parse(text), "Farewell", "Said at exit");
        Assert.Equal(text.Replace("now</value>\r\n  </data>", "now</value>\r\n    <comment>Said at exit</comment>\r\n  </data>"), added);
        var changed = ResxEdits.SetComment(ResxFile.Parse(added), "Farewell", "Changed");
        Assert.Equal("Changed", ResxFile.Parse(changed).Find("Farewell")!.Comment);
        Assert.Equal(text, ResxEdits.SetComment(ResxFile.Parse(added), "Farewell", ""));
    }

    [Fact]
    public void TypedEntriesAreNotEditedAsText()
    {
        Assert.Throws<InvalidOperationException>(() => ResxEdits.SetValue(ResxFile.Parse(Sample()), "Logo", "x"));
    }

    [Fact]
    public void AnEmptyCopyKeepsTheHeaderAndSchema()
    {
        var copy = ResxEdits.EmptyCopy(ResxFile.Parse(Sample()));
        var file = ResxFile.Parse(copy);
        Assert.Empty(file.Entries);
        Assert.Contains("<xsd:schema", copy);
        Assert.Contains("<resheader name=\"version\">", copy);
        Assert.Contains("A hand-written note", copy);
        Assert.EndsWith("  <!-- A hand-written note between entries -->\r\n</root>", copy);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BytesOutsideTheEditStayTheSameThroughTheFileEncoding(bool bom)
    {
        var encoding = new UTF8Encoding(bom);
        var original = encoding.GetPreamble().Concat(encoding.GetBytes(Sample().Replace("Bye", "Tschüss"))).ToArray();
        var (text, detected) = TextEncoding.Decode(original);
        var edited = ResxEdits.SetValue(ResxFile.Parse(text), "Greeting", "Grüß Gott");
        var (bytes, _) = TextEncoding.Encode(edited, detected);
        Assert.Equal(bom, bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble()));
        int prefix = 0;
        while (original[prefix] == bytes[prefix]) prefix++;
        int suffix = 0;
        while (original[^(suffix + 1)] == bytes[^(suffix + 1)]) suffix++;
        var changedOriginal = Encoding.UTF8.GetString(original, prefix, original.Length - prefix - suffix);
        var changedNew = Encoding.UTF8.GetString(bytes, prefix, bytes.Length - prefix - suffix);
        Assert.Equal("Hello &amp; &lt;welcome&gt;", changedOriginal);
        Assert.Equal("Grüß Gott", changedNew);
    }
}
