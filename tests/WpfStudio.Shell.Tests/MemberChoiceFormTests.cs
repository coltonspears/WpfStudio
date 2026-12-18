using WpfStudio.App.Features.MemberRefactoring;
using WpfStudio.Contracts;
using Kinds = WpfStudio.Contracts.MemberRefactoringKinds;
using Options = WpfStudio.Contracts.MemberRefactoringOptions;

namespace WpfStudio.Shell.Tests;

/// <summary>The member refactoring form: what it starts with, what it refuses as the choices change, and what it sends to the worker.</summary>
public sealed class MemberChoiceFormTests
{
    private const string Path = @"C:\App\Person.cs";

    private static readonly MemberRefactoringOffer Constructor = new(Kinds.Constructor, "Generate constructor…", "Person",
        [new("F:Person._name", "_name", "Field", "string _name", true), new("P:Person.Age", "Age", "Property", "int Age", false)],
        [new(Options.NullChecks, "Throw for null arguments", false)], Note: "Members with an initializer start unticked.");

    private static readonly MemberRefactoringOffer Extract = new(Kinds.ExtractInterface, "Extract interface…", "Person",
        [new("M:Person.Save", "Save", "Method", "void Save()", true)], [new(Options.NewFile, "Put it in a new file beside this one", true)], SuggestedName: "IPerson");

    private static readonly MemberRefactoringOffer PullUp = new(Kinds.PullUp, "Pull members up…", "Person",
        [new("M:Person.Save", "Save", "Method", "void Save()", false)], [],
        Destinations: [new("T:Entity", "Entity", "Class", @"C:\App\Entity.cs"), new("T:ISaves", "ISaves", "Interface", null)]);

    [Fact]
    public void OpensOnTheChosenRefactoringWithItsDefaultsAndSwitchesBetweenThem()
    {
        var form = new MemberChoiceFormViewModel(_ => Task.FromResult<string?>(null));
        form.Open(null, Path, 42, 7, [Constructor, Extract, PullUp], Kinds.Constructor);

        Assert.True(form.IsOpen);
        Assert.True(form.HasChoiceOfRefactoring);
        Assert.Equal("Generate constructor · Person", form.Title);
        Assert.False(form.HasName);
        Assert.False(form.HasDestinations);
        Assert.True(form.HasOptions);
        Assert.Equal("1 of 2 chosen", form.Summary);
        Assert.True(form.Members[0].FocusRequested);
        Assert.Equal("SymbolField", form.Members[0].Glyph);
        Assert.True(form.CanApply);
        Assert.Equal((Path, 42, 7L, Kinds.Constructor), (form.Request().Path, form.Request().Position, form.Request().Version, form.Request().Kind));
        Assert.Equal(["F:Person._name"], form.Request().Members);

        form.SelectAllCommand.Execute(null);
        form.Options[0].IsChecked = true;
        Assert.Equal("2 of 2 chosen", form.Summary);
        Assert.Equal(["F:Person._name", "P:Person.Age"], form.Request().Members);
        Assert.Equal([Options.NullChecks], form.Request().Options);

        form.SelectNoneCommand.Execute(null);
        Assert.False(form.CanApply);
        Assert.False(form.ApplyCommand.CanExecute(null));

        form.Offer = PullUp;
        Assert.True(form.HasDestinations);
        Assert.Equal("Entity", form.Destination?.Name);
        Assert.False(form.CanApply);
        form.Members[0].IsChecked = true;
        Assert.True(form.CanApply);
        form.Destination = form.Destinations[1];
        Assert.Equal("T:ISaves", form.Request().Destination);
        Assert.Null(form.Request().Name);
    }

    [Fact]
    public void ExtractInterfaceAsksForAUsableNameAndFocusesIt()
    {
        var form = new MemberChoiceFormViewModel(_ => Task.FromResult<string?>(null));
        form.Open(null, Path, 3, 1, [Extract], Kinds.ExtractInterface);

        Assert.False(form.HasChoiceOfRefactoring);
        Assert.True(form.FocusName);
        Assert.False(form.Members[0].FocusRequested);
        Assert.Equal("IPerson", form.Name);
        Assert.Null(form.NameProblem);
        Assert.Equal([Options.NewFile], form.Request().Options);
        Assert.Equal("IPerson", form.Request().Name);

        form.Name = " ";
        Assert.NotNull(form.NameProblem);
        Assert.False(form.CanApply);
        form.Name = "1Person";
        Assert.NotNull(form.NameProblem);
        form.Name = " IPersonStore ";
        Assert.Null(form.NameProblem);
        Assert.Equal("IPersonStore", form.Request().Name);
    }

    [Fact]
    public async Task ARefusalStaysInTheFormAndSuccessLeavesItToTheReview()
    {
        string? answer = "IPerson already exists in Demo. Choose another name.";
        var submitted = 0;
        var form = new MemberChoiceFormViewModel(submitting =>
        {
            submitted++;
            if (answer is null) submitting.Close();
            return Task.FromResult(answer);
        });
        form.Open(null, Path, 3, 1, [Extract], null);

        await form.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(1, submitted);
        Assert.True(form.IsOpen);
        Assert.Equal(answer, form.Error);
        Assert.False(form.IsBusy);

        form.Name = "IPersonRecord";
        Assert.Equal("", form.Error);
        answer = null;
        await form.ApplyCommand.ExecuteAsync(null);
        Assert.Equal(2, submitted);
        Assert.False(form.IsOpen);

        // Opened again, it starts over from the offer.
        form.Open(null, Path, 3, 2, [Extract], null);
        Assert.Equal("IPerson", form.Name);
        Assert.Equal(2, form.Version);
        form.CancelCommand.Execute(null);
        Assert.False(form.IsOpen);
    }
}
