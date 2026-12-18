using WpfStudio.Contracts;
using WpfStudio.Core.Debugging;
using WpfStudio.Core.Tasks;

namespace WpfStudio.Core.Tests;

/// <summary>What the New task form and "Break at function" suggest beside free text.</summary>
public sealed class SuggestionChoicesTests
{
    private static StudioTask Task(string command, params string[] variables) =>
        new() { Label = command, Command = command, Environment = variables.ToDictionary(name => name, _ => "1") };

    [Fact]
    public void CommandsAreTheCommonProgramsThenTheOnesTasksRunOnceEach()
    {
        var choices = TaskFieldChoices.Commands([Task("dotnet"), Task("  npm run build "), Task("DOTNET"), Task(""), Task("git"), Task("git")]);

        Assert.Equal(["dotnet", "msbuild", "pwsh", "cmd", "npm", "npm run build", "git"], choices);
    }

    [Fact]
    public void VariableNamesAreTheWellKnownOnesThenTheOnesTasksSet()
    {
        var choices = TaskFieldChoices.VariableNames([Task("dotnet", "PATH", "MY_FLAG"), Task("npm", "my_flag", "OTHER")]);

        Assert.Equal(TaskFieldChoices.WellKnownVariables, choices.Take(TaskFieldChoices.WellKnownVariables.Count));
        Assert.Equal(["MY_FLAG", "OTHER"], choices.Skip(TaskFieldChoices.WellKnownVariables.Count));
        Assert.Contains("DOTNET_ENVIRONMENT", choices);
        Assert.Contains("ASPNETCORE_ENVIRONMENT", choices);
    }

    [Fact]
    public void ALargeTasksFileAddsABoundedNumberOfChoices()
    {
        var tasks = Enumerable.Range(0, 500).Select(index => Task("tool" + index, "VAR" + index)).ToArray();

        Assert.Equal(TaskFieldChoices.WellKnownCommands.Count + TaskFieldChoices.MaxUsed, TaskFieldChoices.Commands(tasks).Count);
        Assert.Equal(TaskFieldChoices.WellKnownVariables.Count + TaskFieldChoices.MaxUsed, TaskFieldChoices.VariableNames(tasks).Count);
    }

    private static SymbolSearchResult Symbol(string name, string kind, string? container) => new(name, kind, container, new SourceLocation("C:/s/File.cs", 0, 0, 1, 1, ""));

    [Fact]
    public void FunctionNamesAreMethodsAsTypeAndNameInSearchOrder()
    {
        var names = FunctionBreakpointNames.From(
        [
            Symbol("Save", "Method", "Shop.Orders.Order"),
            Symbol("Order", "Class", "Shop.Orders"),
            Symbol("Save", "Method", "Shop.Orders.Order"),
            Symbol("Order", "Constructor", "Shop.Orders.Order"),
            Symbol("Total", "Property", "Shop.Orders.Order"),
            Symbol("Find", "Method", "Shop.Data.Repository<T>"),
            Symbol("Main", "Method", null),
        ]);

        Assert.Equal(["Order.Save", "Repository.Find", "Main"], names);
    }

    [Fact]
    public void FunctionNamesAreBounded()
    {
        var symbols = Enumerable.Range(0, 100).Select(index => Symbol("Run" + index, "Method", "App.Jobs"));

        Assert.Equal(FunctionBreakpointNames.MaxSuggestions, FunctionBreakpointNames.From(symbols).Count);
    }
}
