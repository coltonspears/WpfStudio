using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WpfStudio.Workspace.Tests;

/// <summary>Rename file to match type: when it is offered, and the name the file gets.</summary>
public sealed class TypeFileRenamerTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "WpfStudio-TypeFiles-Rename");

    private static (TypeFileRenamePlan? Plan, string? Problem) Find(string source, string file, params string[] existing)
    {
        var root = (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(source).GetRoot();
        var taken = existing.Select(name => Path.Combine(Folder, name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return TypeFileRenamer.Find(root, Path.Combine(Folder, file), path => taken.Contains(path));
    }

    [Theory]
    [InlineData("namespace App;\npublic class Customer { }", "Class1.cs", "Customer.cs")]
    [InlineData("namespace App;\npublic record Point(int X, int Y);", "Types.cs", "Point.cs")]
    [InlineData("namespace App;\ninternal enum Color { Red }", "Enums.cs", "Color.cs")]
    [InlineData("namespace App;\npublic interface IShape { }", "Shape.cs", "IShape.cs")]
    [InlineData("public delegate void Changed();", "Delegates.cs", "Changed.cs")]
    [InlineData("namespace App;\npublic class Result<T> { }", "Results.cs", "Result.cs")]
    [InlineData("namespace App;\npublic class Customer { }\ninternal class CustomerHelper { }\nfile class Cache { }", "Model.cs", "Customer.cs")]
    [InlineData("namespace App;\ninternal class Customer { }\nfile class Cache { }", "Model.cs", "Customer.cs")]
    [InlineData("namespace App;\npublic partial class Customer { }\npublic partial class Customer { }", "Model.cs", "Customer.cs")]
    [InlineData("namespace App;\npublic class Customer { public class Nested { } }", "Model.cs", "Customer.cs")]
    public void TheFileIsRenamedAfterItsType(string source, string file, string expected)
    {
        var (plan, problem) = Find(source, file);
        Assert.Null(problem);
        Assert.Equal(expected, Path.GetFileName(plan!.NewPath));
        Assert.Equal(Path.Combine(Folder, file), plan.OldPath);
    }

    [Theory]
    [InlineData("namespace App;\npublic class Customer { }", "Customer.cs", "already named after Customer")]
    [InlineData("namespace App;\npublic partial class MainWindow { }", "View.xaml.cs", "code-behind")]
    [InlineData("namespace App;\npublic partial class Customer { }", "Customer.Validation.cs", "name in parts")]
    [InlineData("namespace App;\npublic class A { }\npublic class B { }", "Model.cs", "several types")]
    [InlineData("namespace App;\ninternal class A { }\ninternal class B { }", "Model.cs", "several types")]
    [InlineData("namespace App;\npublic class Customer { }", "Customer.g.cs", "generated")]
    [InlineData("namespace App;", "Empty.cs", "declares no type")]
    public void TheRenameIsNotOffered(string source, string file, string reason)
    {
        var (plan, problem) = Find(source, file);
        Assert.Null(plan);
        Assert.Contains(reason, problem);
    }

    [Fact]
    public void ATakenNameIsNotOffered()
    {
        var (plan, problem) = Find("namespace App;\npublic class Customer { }", "Class1.cs", "Customer.cs");
        Assert.Null(plan);
        Assert.Contains("Customer.cs already exists", problem);
    }

    [Fact]
    public void AGenericTypeWhosePlainNameIsTakenGetsBraces()
    {
        var (plan, _) = Find("namespace App;\npublic class Result<T> { }", "Results.cs", "Result.cs");
        Assert.Equal("Result{T}.cs", Path.GetFileName(plan!.NewPath));
    }

    [Fact]
    public void ANameThatDiffersOnlyInCaseIsStillOffered()
    {
        var (plan, problem) = Find("namespace App;\npublic class Customer { }", "customer.cs", "customer.cs");
        Assert.Null(problem);
        Assert.Equal("Customer.cs", Path.GetFileName(plan!.NewPath));
    }
}
