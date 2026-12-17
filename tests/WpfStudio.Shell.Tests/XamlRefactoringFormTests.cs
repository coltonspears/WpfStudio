using WpfStudio.App.Features.XamlRefactoring;
using WpfStudio.Contracts;
using Kinds = WpfStudio.Contracts.XamlRefactoringKinds;

namespace WpfStudio.Shell.Tests;

/// <summary>The XAML refactoring form: what it suggests, what it refuses as the choices change, and what it sends to the worker.</summary>
public sealed class XamlRefactoringFormTests
{
    private static readonly XamlRefactoringRequest Request = new(new XamlCompletionRequest(@"C:\App\View.xaml", "<Grid />", 0, 3));
    private static readonly XamlResourceTarget Root = new("root", "This file (Grid)", ["Accent"], OtherUses: 2);
    private static readonly XamlResourceTarget Application = new("app", "App.xaml", [], DynamicOnlyReason: "App.xaml is loaded after this view is created.");

    [Fact]
    public void ExtractToResourceSuggestsAKeyChecksItAsTypedAndForcesDynamicWhereStaticCannotReach()
    {
        var form = new XamlRefactoringFormViewModel(_ => Task.FromResult<string?>(null));
        form.Open(null!, Request, new(Kinds.ExtractResource, "Extract Background value to a resource…",
            new XamlRefactoringForm(SuggestedKey: "AccentBrush", Targets: [Application, Root])));

        Assert.True(form.IsOpen);
        Assert.Equal("Extract Background value to a resource", form.Title);
        Assert.Same(Root, form.Target);
        Assert.Equal("AccentBrush", form.Key);
        Assert.Null(form.KeyProblem);
        Assert.True(form.CanApply);
        Assert.Equal("Also replace 2 identical values", form.ReplaceAllLabel);

        form.Key = "Accent";
        Assert.Equal("This file (Grid) already has a resource 'Accent'.", form.KeyProblem);
        Assert.False(form.ApplyCommand.CanExecute(null));
        form.Key = "1st";
        Assert.NotNull(form.KeyProblem);
        form.Key = "Panel.Accent";
        Assert.True(form.ApplyCommand.CanExecute(null));

        Assert.False(form.IsDynamic);
        form.Target = Application;
        Assert.True(form.IsDynamic);
        Assert.False(form.CanChooseStatic);
        Assert.False(form.HasOtherUses);
        form.ReplaceAll = true;
        Assert.Equal(new XamlRefactoringChoices(Key: "Panel.Accent", Target: "app", Dynamic: true), form.Choices());
    }

    [Fact]
    public void ExtractToStyleCountsTheSiblingsTheTickedAttributesFitAndAllowsAnImplicitStyle()
    {
        var form = new XamlRefactoringFormViewModel(_ => Task.FromResult<string?>(null));
        form.Open(null!, Request, new(Kinds.ExtractStyle, "Extract Button attributes to a style…", new XamlRefactoringForm(
            SuggestedKey: "ButtonStyle", Targets: [Root], TargetType: "Button",
            Setters: [new("Padding", "8,4", true), new("Foreground", "Red", true), new("Margin", "4", false, "Layout of this element")],
            Siblings: [["Padding=8,4", "Foreground=Red"], ["Padding=8,4", "Foreground=Blue"], ["Padding=8,4", "Foreground=Red", "Style={StaticResource Base}"]])));

        Assert.Equal(1, form.MatchingSiblings);
        Assert.Equal("Also use it on 1 sibling with the same values", form.SiblingsLabel);
        form.ApplyToSiblings = true;
        form.Setters[1].IsSelected = false;
        Assert.Equal(2, form.MatchingSiblings);
        form.Setters[0].IsSelected = false;
        Assert.False(form.HasMatchingSiblings);
        Assert.False(form.ApplyToSiblings);
        Assert.False(form.CanApply);

        form.Setters[0].IsSelected = true;
        form.Key = "";
        Assert.NotNull(form.KeyProblem);
        form.IsImplicit = true;
        Assert.Null(form.KeyProblem);
        Assert.True(form.CanApply);
        var choices = form.Choices();
        Assert.Equal("", choices.Key);
        Assert.Equal(["Padding"], choices.Properties);
        Assert.False(choices.ApplyToSiblings);
    }

    [Fact]
    public void WrapNeedsAContainerAndBindingOptionsStartFromTheBinding()
    {
        var form = new XamlRefactoringFormViewModel(_ => Task.FromResult<string?>(null));
        form.Open(null!, Request, new(Kinds.Wrap, "Wrap in…", new XamlRefactoringForm(Choices: ["Grid", "StackPanel"])));
        Assert.Equal("Grid", form.Container);
        form.Container = " ";
        Assert.False(form.CanApply);
        form.Container = "local:Card";
        Assert.Equal(new XamlRefactoringChoices(Container: "local:Card"), form.Choices());

        form.Open(null!, Request, new(Kinds.BindingOptions, "Binding options…", new XamlRefactoringForm(Mode: "TwoWay")));
        Assert.False(form.IsWrap);
        Assert.True(form.IsBinding);
        Assert.Equal("TwoWay", form.Mode);
        Assert.Equal("Default", form.UpdateSourceTrigger);
        form.FallbackValue = "n/a";
        Assert.Equal(new XamlRefactoringChoices(Mode: "TwoWay", UpdateSourceTrigger: "Default", FallbackValue: "n/a"), form.Choices());
    }

    [Fact]
    public async Task AWorkerRefusalStaysInTheOpenFormAndOnlyFormKindsAskFirst()
    {
        var form = new XamlRefactoringFormViewModel(_ => Task.FromResult<string?>("App.xaml changed. Try again."));
        form.Open(null!, Request, new(Kinds.Wrap, "Wrap in…", new XamlRefactoringForm(Choices: ["Border"])));
        await form.ApplyCommand.ExecuteAsync(null);
        Assert.True(form.IsOpen);
        Assert.Equal("App.xaml changed. Try again.", form.Error);
        form.Container = "Grid";
        Assert.Equal("", form.Error);

        Assert.True(XamlRefactoringFormViewModel.NeedsForm(new(Kinds.ExtractResource, "", new XamlRefactoringForm())));
        Assert.False(XamlRefactoringFormViewModel.NeedsForm(new(Kinds.RemoveWrapper, "Remove Border")));
        Assert.False(XamlRefactoringFormViewModel.NeedsForm(new(Kinds.AddDesignDataContext, "Add d:DataContext", new XamlRefactoringForm(TypeName: "Demo.OrderViewModel"))));
    }
}
