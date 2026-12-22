using Microsoft.CodeAnalysis.CSharp;
using WpfStudio.Core.Projects;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Core.Tests;

/// <summary>The names Solution Explorer accepts, the namespace a new file gets, and the text of each new C# type.</summary>
public sealed class ItemNameTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "Shop");

    [Theory]
    [InlineData("Customer")]
    [InlineData("_cache")]
    [InlineData("Größe")]
    [InlineData("Order2")]
    public void TypeNamesThatAreIdentifiersAreAccepted(string name) => Assert.Null(ItemNames.TypeNameProblem(name));

    [Theory]
    [InlineData("", "Enter a name.")]
    [InlineData("  ", "Enter a name.")]
    [InlineData(" Customer", "Remove the spaces around the name.")]
    [InlineData("Customer.cs", "Enter the type's name without .cs.")]
    [InlineData("class", "'class' is a C# keyword. Choose another name.")]
    [InlineData("2Fast", "A type name cannot start with a digit.")]
    [InlineData("Customer-View", "Use letters, digits and underscores only.")]
    [InlineData("Customer View", "Use letters, digits and underscores only.")]
    public void TypeNamesSayWhatIsWrongWithThem(string name, string reason) => Assert.Equal(reason, ItemNames.TypeNameProblem(name));

    [Theory]
    [InlineData("notes.txt")]
    [InlineData(".editorconfig")]
    [InlineData("appsettings.Development.json")]
    [InlineData("Read me first.md")]
    [InlineData("console.log")]
    public void OrdinaryFileNamesAreAccepted(string name) => Assert.Null(ItemNames.FileNameProblem(name));

    [Theory]
    [InlineData("", "Enter a name.")]
    [InlineData("..", "Enter a name, not a path.")]
    [InlineData(@"Views\Page.xaml", "Enter a name without a folder. Choose the folder in Solution Explorer first.")]
    [InlineData("../escape.txt", "Enter a name without a folder. Choose the folder in Solution Explorer first.")]
    [InlineData("what?.txt", "A name cannot contain ?")]
    [InlineData("a:b", "A name cannot contain :")]
    [InlineData("tab\there", "The name contains a control character.")]
    [InlineData("trailing.", "A name cannot end with a space or a dot.")]
    [InlineData("trailing ", "A name cannot end with a space or a dot.")]
    [InlineData(" leading", "A name cannot start with a space.")]
    [InlineData("CON", "Windows reserves the name CON.")]
    [InlineData("nul.txt", "Windows reserves the name NUL.")]
    [InlineData("com1.cs", "Windows reserves the name COM1.")]
    public void FileNamesWindowsRefusesSayWhy(string name, string reason) => Assert.Equal(reason, ItemNames.FileNameProblem(name));

    [Fact]
    public void AFileNameLongerThanWindowsAllowsIsRefused() => Assert.Equal("The name is longer than 255 characters.", ItemNames.FileNameProblem(new string('a', 256)));

    [Theory]
    [InlineData("bin")]
    [InlineData("OBJ")]
    [InlineData(".git")]
    [InlineData(".vs")]
    public void BuildAndToolFoldersAreNeverCreated(string name)
    {
        Assert.Contains("kept for build output and tools", ItemNames.FolderNameProblem(name));
        Assert.True(ItemNames.IsProtectedFolder(name));
    }

    [Theory]
    [InlineData("Shop.Core", null)]
    [InlineData("Shop", null)]
    [InlineData("Shop Core", "Use a name without spaces: it becomes the project's namespace.")]
    [InlineData("Shop..Core", "Use letters, digits, underscores and single dots only, with no part starting with a digit.")]
    [InlineData("Shop.2nd", "Use letters, digits, underscores and single dots only, with no part starting with a digit.")]
    [InlineData("Shop.new", "'new' is a C# keyword. Choose another name.")]
    [InlineData("obj", "'obj' is kept for build output and tools. Choose another name.")]
    public void ProjectNamesMustSuitAFolderAFileAndANamespace(string name, string? reason) => Assert.Equal(reason, ItemNames.ProjectNameProblem(name));

    [Fact]
    public void ANewFilesNamespaceFollowsItsFolders()
    {
        var project = Path.Combine(Root, "Shop.App");
        Assert.Equal("Shop.App", ItemNames.NamespaceForFolder("Shop.App", project, project));
        Assert.Equal("Shop.App.Views.Orders", ItemNames.NamespaceForFolder("Shop.App", project, Path.Combine(project, "Views", "Orders")));
        // What a namespace cannot hold is replaced, as Visual Studio does: a digit first, a dash, a keyword.
        Assert.Equal("Shop.App._2024.Year_End._new", ItemNames.NamespaceForFolder("Shop.App", project, Path.Combine(project, "2024", "Year-End", "new")));
        // A folder that is not in the project has no folders to add.
        Assert.Equal("Shop.App", ItemNames.NamespaceForFolder("Shop.App", project, Path.Combine(Root, "Elsewhere")));
        Assert.Equal("Views", ItemNames.NamespaceForFolder("", project, Path.Combine(project, "Views")));
    }

    [Theory]
    [InlineData("Shop.App.csproj", "Shop.App")]
    [InlineData("Shop-App.csproj", "Shop_App")]
    [InlineData("My Shop.csproj", "My_Shop")]
    [InlineData("3D.Viewer.csproj", "_3D.Viewer")]
    public void TheDefaultRootNamespaceIsTheProjectNameMadeSafe(string file, string expected) => Assert.Equal(expected, ItemNames.DefaultRootNamespace(Path.Combine(Root, file)));

    [Fact]
    public void EachNewTypeIsPinnedAndTheCaretWaitsInsideIt()
    {
        var created = CodeFileTemplates.Create(CodeItemKind.Class, "Shop.Models", "Customer", fileScopedNamespace: true);
        Assert.Equal("namespace Shop.Models;\n\npublic class Customer\n{\n    \n}\n", created.Text);
        Assert.Equal("namespace Shop.Models;\n\npublic class Customer\n{\n    ".Length, created.CaretOffset);

        Assert.Equal("namespace Shop.Models;\n\npublic interface ICustomer\n{\n    \n}\n", CodeFileTemplates.Create(CodeItemKind.Interface, "Shop.Models", "ICustomer", true).Text);
        Assert.Equal("namespace Shop.Models;\n\npublic enum Colour\n{\n    \n}\n", CodeFileTemplates.Create(CodeItemKind.Enum, "Shop.Models", "Colour", true).Text);
        Assert.Equal("namespace Shop.Models;\n\npublic struct Point\n{\n    \n}\n", CodeFileTemplates.Create(CodeItemKind.Struct, "Shop.Models", "Point", true).Text);

        var record = CodeFileTemplates.Create(CodeItemKind.Record, "Shop.Models", "Order", true);
        Assert.Equal("namespace Shop.Models;\n\npublic record Order();\n", record.Text);
        Assert.Equal("public record Order(", record.Text[..record.CaretOffset].Split('\n')[^1]);
    }

    [Fact]
    public void AnOlderCompilerGetsABlockNamespaceWithTheTypeIndented()
    {
        var created = CodeFileTemplates.Create(CodeItemKind.Class, "Shop.Models", "Customer", fileScopedNamespace: false);
        Assert.Equal("namespace Shop.Models\n{\n    public class Customer\n    {\n        \n    }\n}\n", created.Text);
        Assert.Equal("        ", created.Text[..created.CaretOffset].Split('\n')[^1]);
        Assert.Equal("namespace Shop.Models\n{\n    public record Order();\n}\n", CodeFileTemplates.Create(CodeItemKind.Record, "Shop.Models", "Order", false).Text);
        // A project without a namespace gets the type alone.
        Assert.Equal("public class Customer\n{\n    \n}\n", CodeFileTemplates.Create(CodeItemKind.Class, "", "Customer", true).Text);
    }

    [Theory]
    [MemberData(nameof(EveryTemplate))]
    public void EveryNewTypeParsesWithoutErrorsInTheLanguageVersionItIsWrittenFor(CodeItemKind kind, bool fileScoped)
    {
        var text = CodeFileTemplates.Create(kind, "Shop.Models", "Thing", fileScoped).Text;
        // Records came with C# 9 and file-scoped namespaces with C# 10; the block form must parse on the older compiler.
        var version = fileScoped ? LanguageVersion.CSharp10 : kind == CodeItemKind.Record ? LanguageVersion.CSharp9 : LanguageVersion.CSharp7_3;
        var tree = CSharpSyntaxTree.ParseText(text, new CSharpParseOptions(version));
        Assert.Empty(tree.GetDiagnostics());
    }

    public static TheoryData<CodeItemKind, bool> EveryTemplate()
    {
        var data = new TheoryData<CodeItemKind, bool>();
        foreach (var kind in Enum.GetValues<CodeItemKind>())
        {
            data.Add(kind, true);
            data.Add(kind, false);
        }
        return data;
    }

    [Theory]
    [InlineData("14.0", "net10.0-windows", true)]
    [InlineData("10.0", "net48", true)]
    [InlineData("9.0", "net10.0", false)]
    [InlineData("7.3", "net48", false)]
    [InlineData("", "net8.0-windows", true)]
    [InlineData("latest", "net6.0", true)]
    [InlineData("", "net48", false)]
    [InlineData("", "net472", false)]
    [InlineData("default", "netcoreapp3.1", false)]
    [InlineData("", "netstandard2.0", false)]
    [InlineData("", "net5.0", false)]
    [InlineData(null, null, false)]
    public void FileScopedNamespacesNeedCSharpTen(string? language, string? framework, bool expected) =>
        Assert.Equal(expected, CodeFileTemplates.SupportsFileScopedNamespaces(language, framework));

    [Fact]
    public void TheTypeAFileIsNamedAfterIsFoundAtItsName()
    {
        const string text = "namespace Shop;\n\n// class Customer was a struct once\n/// <summary>The class Customer.</summary>\npublic sealed partial class Customer : Entity\n{\n    private const string Kind = \"class Customer\";\n}\n";
        var offset = ItemNames.FindTypeDeclaration(text, "Customer");
        Assert.Equal(text.IndexOf("Customer : Entity", StringComparison.Ordinal), offset);
        Assert.Equal(-1, ItemNames.FindTypeDeclaration(text, "Custom"));
        Assert.Equal(-1, ItemNames.FindTypeDeclaration(text, "Entity"));
        Assert.True(ItemNames.FindTypeDeclaration("public readonly record struct Point(int X);", "Point") > 0);
        Assert.True(ItemNames.FindTypeDeclaration("internal interface ICustomer { }", "ICustomer") > 0);
        Assert.True(ItemNames.FindTypeDeclaration("enum Colour { Red }", "Colour") > 0);
    }

    [Fact]
    public void AMovedFilesNamespaceIsRewrittenOnlyWhenItDeclaresExactlyOne()
    {
        Assert.Equal("using System;\n\nnamespace Shop.Views;\n\nclass A { }\n", ItemNames.WithNamespace("using System;\n\nnamespace Shop.Models;\n\nclass A { }\n", "Shop.Views"));
        Assert.Equal("namespace Shop.Views\n{\n    class A { }\n}\n", ItemNames.WithNamespace("namespace Shop.Models\n{\n    class A { }\n}\n", "Shop.Views"));
        Assert.Equal("Shop.Models", ItemNames.DeclaredNamespace("namespace Shop.Models;\nclass A { }"));
        // Nothing to offer: already right, no namespace at all, or two of them.
        Assert.Null(ItemNames.WithNamespace("namespace Shop.Views;\nclass A { }", "Shop.Views"));
        Assert.Null(ItemNames.WithNamespace("class A { }", "Shop.Views"));
        Assert.Null(ItemNames.WithNamespace("namespace A { }\nnamespace B { }", "Shop.Views"));
        Assert.Null(ItemNames.DeclaredNamespace("namespace A { }\nnamespace B { }"));
    }
}
