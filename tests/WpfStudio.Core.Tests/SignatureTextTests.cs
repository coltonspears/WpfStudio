using WpfStudio.Core.Refactoring;

namespace WpfStudio.Core.Tests;

public sealed class SignatureTextTests
{
    [Theory]
    [InlineData("int")]
    [InlineData("string?")]
    [InlineData("List<Customer>")]
    [InlineData("System.Collections.Generic.Dictionary<string, List<int?>>")]
    [InlineData("int[]")]
    [InlineData("int[,][]")]
    [InlineData("(int Count, string Name)")]
    [InlineData("global::System.Action<int>")]
    [InlineData("Func<(int, int), bool>?")]
    public void TypeNamesAreAccepted(string type) => Assert.Null(SignatureText.TypeProblem(type));

    [Theory]
    [InlineData("")]
    [InlineData("int[")]
    [InlineData("List<")]
    [InlineData("List<int")]
    [InlineData("1abc")]
    [InlineData("class")]
    [InlineData("(int)")]
    [InlineData("int x")]
    [InlineData("a.class")]
    public void WhatIsNotATypeIsRefused(string type) => Assert.NotNull(SignatureText.TypeProblem(type));

    [Theory]
    [InlineData("count", null)]
    [InlineData("_value2", null)]
    [InlineData("@class", null)]
    [InlineData("value", null)]
    [InlineData("class", "keyword")]
    [InlineData("2nd", "not a C# name")]
    [InlineData("first name", "not a C# name")]
    public void NamesFollowTheCSharpRules(string name, string? problem)
    {
        var found = SignatureText.NameProblem(name);
        if (problem is null) Assert.Null(found);
        else Assert.Contains(problem, found);
    }

    [Fact]
    public void ThePreviewWritesTheParametersAsADeclarationDoes()
    {
        var parameters = new[] { SignatureText.Parameter("ref", "int", "count", null), SignatureText.Parameter("", "string", "name", "\"x\"") };
        Assert.Equal("public void Save(ref int count, string name = \"x\")", SignatureText.Preview("public void Save", "(", ")", parameters));
        Assert.Equal("int this[]", SignatureText.Preview("int this", "[", "]", []));
    }

    [Theory]
    [InlineData("Settings.Timeout", "timeout")]
    [InlineData("service.GetCustomerName()", "customerName")]
    [InlineData("items.Count * 2", "value")]
    [InlineData("x + y", "y")]
    [InlineData("\"Hello world\"", "text")]
    [InlineData("this.@class", "value")]
    public void SuggestedNamesComeFromTheLastName(string expression, string expected) => Assert.Equal(expected, SignatureText.SuggestName(expression));
}
