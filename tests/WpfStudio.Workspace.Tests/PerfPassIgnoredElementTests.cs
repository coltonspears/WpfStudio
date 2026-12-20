using System.Text;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// Every analyzer skips the elements <see cref="XamlSchemaService.IgnoredElement"/> calls ignored, and each element now keeps that
/// answer. These compare it, for every element, with judging each element and all its ancestors afresh, as it was judged before.
/// </summary>
public sealed class PerfPassIgnoredElementTests
{
    private const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    [Fact]
    public void EveryElementOfTheRepositorysXamlIsIgnoredExactlyAsBefore()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "WpfStudio.sln"))) root = root.Parent;
        Assert.NotNull(root);
        var files = new[] { "src", "tests" }.SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root!.FullName, folder), "*.xaml", SearchOption.AllDirectories))
            .Where(path => !path.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar) && !path.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .ToArray();
        Assert.True(files.Length >= 50, $"Only {files.Length} XAML files were found.");
        var random = new Random(1218);
        // The repository's views use design-time attributes but no ignored elements: these check that nothing else is ignored.
        // The generated markup below is where elements are ignored.
        int elements = files.Sum(path =>
        {
            var text = File.ReadAllText(path);
            Compare(text, random, path);
            return XamlSyntax.Read(text, CancellationToken.None).Count;
        });
        Assert.True(elements > 1000, $"Only {elements} elements were compared.");
    }

    [Fact]
    public void EveryElementOfGeneratedMarkupIsIgnoredExactlyAsBefore()
    {
        var random = new Random(20261218);
        int ignored = 0;
        for (int document = 0; document < 600; document++) ignored += Compare(Generate(random), random, $"generated document {document}");
        Assert.True(ignored > 1000, $"Only {ignored} generated elements were ignored.");
    }

    [Theory]
    // Ignorable declared on an inner element applies to it and below, and a prefix declared again further in means something else there.
    [InlineData("<Grid xmlns=\"p\" xmlns:d=\"" + XamlSyntax.Design + "\"><d:Thing><Button/></d:Thing><Button/></Grid>", "False True True False")]
    [InlineData("<Grid xmlns=\"p\" xmlns:mc=\"" + Compatibility + "\" xmlns:a=\"urn:a\"><Panel mc:Ignorable=\"a\"><a:Extra><Button/></a:Extra></Panel><a:Extra/></Grid>", "False False True True False")]
    [InlineData("<Grid xmlns=\"p\" xmlns:mc=\"" + Compatibility + "\" xmlns:a=\"urn:a\" mc:Ignorable=\"a\"><Panel xmlns:a=\"urn:b\"><a:Extra/></Panel></Grid>", "False False False")]
    [InlineData("<mc:AlternateContent xmlns:mc=\"" + Compatibility + "\"><mc:Choice><Button xmlns=\"p\"/></mc:Choice></mc:AlternateContent>", "True True True")]
    public void KnownCases(string markup, string expected)
    {
        var elements = XamlSyntax.Read(markup, CancellationToken.None);
        Assert.Equal(expected, string.Join(" ", elements.Select(element => Before(element).ToString())));
        // Asked from the innermost element first, then the outer ones, as an analyzer that starts deep in the file does.
        Assert.Equal(expected, string.Join(" ", elements.Reverse().Select(XamlSchemaService.IgnoredElement).Reverse().Select(answer => answer.ToString())));
    }

    /// <summary>Asks every element of a fresh parse in a random order, and compares each answer with the old one. Returns how many were ignored.</summary>
    private static int Compare(string text, Random random, string name)
    {
        var expected = XamlSyntax.Read(text, CancellationToken.None).Select(Before).ToArray();
        var elements = XamlSyntax.Read(text, CancellationToken.None);
        Assert.Equal(expected.Length, elements.Count);
        var actual = new bool[elements.Count];
        foreach (var index in Enumerable.Range(0, elements.Count).OrderBy(_ => random.Next())) actual[index] = XamlSchemaService.IgnoredElement(elements[index]);
        for (int i = 0; i < expected.Length; i++)
            Assert.True(expected[i] == actual[i], $"{name}: element {i} <{elements[i].Name}> at {elements[i].Start} was {(expected[i] ? "" : "not ")}ignored before.");
        // Asking again gives the kept answer, which is the same.
        Assert.Equal(actual, elements.Select(XamlSchemaService.IgnoredElement).ToArray());
        return expected.Count(answer => answer);
    }

    private static string Generate(Random random)
    {
        string[] prefixes = ["", "d", "mc", "a", "b", "x"];
        string[] uris = ["http://schemas.microsoft.com/winfx/2006/xaml/presentation", XamlSyntax.Design, Compatibility, "urn:a", "urn:b", XamlSyntax.Language];
        var text = new StringBuilder();
        void Element(int depth)
        {
            var prefix = prefixes[random.Next(prefixes.Length)];
            var name = (prefix.Length == 0 ? "" : prefix + ":") + (random.Next(2) == 0 ? "Panel" : "Grid.Row");
            text.Append('<').Append(name);
            for (int i = random.Next(4); i > 0; i--)
            {
                var declared = prefixes[random.Next(prefixes.Length)];
                text.Append(' ').Append(declared.Length == 0 ? "xmlns" : "xmlns:" + declared).Append("=\"").Append(uris[random.Next(uris.Length)]).Append('"');
            }
            if (random.Next(3) == 0)
                text.Append(" mc:Ignorable=\"").Append(string.Join(" ", Enumerable.Range(0, random.Next(1, 3)).Select(_ => prefixes[random.Next(1, prefixes.Length)]))).Append('"');
            if (depth > 10 || random.Next(4) == 0)
            {
                text.Append("/>");
                return;
            }
            text.Append('>');
            for (int i = random.Next(4); i > 0; i--) Element(depth + 1);
            // Now and then a closing tag is missing, as while typing.
            if (random.Next(15) != 0) text.Append("</").Append(name).Append('>');
        }
        Element(0);
        return text.ToString();
    }

    /// <summary>The answer as it was computed before each element kept it: the element and every ancestor judged afresh.</summary>
    private static bool Before(XamlSyntax.Element element)
    {
        for (var current = element; current is not null; current = current.Parent)
            if (current.Namespace is XamlSyntax.Design or Compatibility || current.Namespace is { } ns && IgnoredNamespaceBefore(current, ns)) return true;
        return false;
    }

    private static bool IgnoredNamespaceBefore(XamlSyntax.Element element, string uri)
    {
        for (var current = element; current is not null; current = current.Parent)
        {
            var ignorable = current.Attribute(Compatibility, "Ignorable");
            if (ignorable is null) continue;
            if (ignorable.Value.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(prefix => current.LookupNamespace(prefix) == uri)) return true;
        }
        return false;
    }
}
