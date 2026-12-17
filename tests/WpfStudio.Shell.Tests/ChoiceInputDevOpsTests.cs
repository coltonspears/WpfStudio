using WpfStudio.App.Features.DevOps;
using WpfStudio.Core.DevOps;

namespace WpfStudio.Shell.Tests;

/// <summary>The DevOps workbench's pickers: a pull request's target and work items, a pipeline's branch, and the branch template.</summary>
public sealed partial class DevOpsWorkbenchTests
{
    [Fact]
    public Task APullRequestTargetsABranchTheRemoteHasAndLinksOnlyNumbers() => OnDispatcherAsync(async () =>
    {
        await using var context = await Context.ConnectedAsync(AzureRemote);
        await context.Fixture.RunAsync("switch", "-c", "feature/7-login");
        await context.Fixture.CommitAsync("login.cs", "Fix login AB#9");
        await context.Fixture.CommitAsync("tests.cs", "Add tests");
        await context.Git.RefreshCommand.ExecuteAsync(null);
        await context.DevOps.WhenIdleAsync();
        context.Git.CreatePullRequestCommand.Execute(null);
        await context.DevOps.WhenIdleAsync();

        var form = context.DevOps.NewPullRequest;
        // The dropdown holds the remote's branches without the source, and shows the target the form chose.
        Assert.Equal(["develop", "main"], form.TargetChoices.Items);
        Assert.Equal("main", form.TargetChoices.Text);
        Assert.Null(form.TargetBranchProblem);
        Assert.True(form.CreateCommand.CanExecute(null));

        form.TargetChoices.Text = "mian";
        Assert.Equal("mian", form.TargetBranch);
        Assert.Contains("no branch mian", form.TargetBranchProblem, StringComparison.Ordinal);
        Assert.False(form.CreateCommand.CanExecute(null));
        form.TargetChoices.Text = "Main";
        Assert.Contains("case-sensitive", form.TargetBranchProblem, StringComparison.Ordinal);
        form.TargetChoices.Text = "feature/7-login";
        Assert.Contains("into itself", form.TargetBranchProblem, StringComparison.Ordinal);
        Assert.False(form.CreateCommand.CanExecute(null));
        form.TargetChoices.Text = "main";
        await context.DevOps.WhenIdleAsync();
        Assert.Null(form.TargetBranchProblem);
        Assert.True(form.CreateCommand.CanExecute(null));

        form.WorkItems = "7, x";
        Assert.Contains("“x” is not a work item number", form.WorkItemsProblem, StringComparison.Ordinal);
        Assert.False(form.CreateCommand.CanExecute(null));
        form.WorkItems = "#7, AB#9";
        Assert.Null(form.WorkItemsProblem);
        Assert.True(form.CreateCommand.CanExecute(null));

        context.Dialogs.Confirmations.Enqueue(true);
        await form.CreateCommand.ExecuteAsync(null);
        await context.DevOps.WhenIdleAsync();
        Assert.Contains(context.Provider.Calls, call => call.StartsWith("create feature/7-login → main ", StringComparison.Ordinal) && call.EndsWith(" [7,9]", StringComparison.Ordinal));
    });

    [Fact]
    public Task APipelineRunsOnABranchChosenFromTheRemotesList() => OnDispatcherAsync(async () =>
    {
        await using var context = await Context.ConnectedAsync(AzureRemote);
        var devOps = context.DevOps;
        devOps.SelectedTab = DevOpsViewModel.PipelinesTab;
        await devOps.WhenIdleAsync();
        var pipelines = devOps.Pipelines;

        pipelines.RunPipelineCommand.Execute(new DevOpsPipeline("9", "CI", "https://x"));
        await devOps.WhenIdleAsync();
        Assert.True(pipelines.IsRunFormOpen);
        Assert.Equal("Run CI", pipelines.RunFormTitle);
        Assert.Equal(context.Git.Branch, pipelines.RunBranch);
        Assert.Equal(["develop", "feature/7-login", "main"], pipelines.RunBranchChoices.Items);
        Assert.Contains("branches", context.Provider.Calls);
        Assert.True(pipelines.StartRunCommand.CanExecute(null));

        pipelines.RunBranchChoices.Text = "my branch";
        Assert.Contains("spaces", pipelines.RunBranchProblem, StringComparison.Ordinal);
        Assert.False(pipelines.StartRunCommand.CanExecute(null));
        pipelines.RunBranchChoices.Text = "";
        Assert.Contains("Choose the branch", pipelines.RunBranchProblem, StringComparison.Ordinal);
        Assert.False(pipelines.StartRunCommand.CanExecute(null));
        // A name the list does not hold may be a tag: it is a warning, and Run stays offered.
        pipelines.RunBranchChoices.Text = "v2";
        Assert.Null(pipelines.RunBranchProblem);
        Assert.Contains("no branch v2", pipelines.RunBranchNote, StringComparison.Ordinal);
        Assert.True(pipelines.StartRunCommand.CanExecute(null));

        pipelines.CloseRunFormCommand.Execute(null);
        Assert.False(pipelines.IsRunFormOpen);
        Assert.DoesNotContain(context.Provider.Calls, call => call.StartsWith("queue", StringComparison.Ordinal));

        pipelines.RunPipelineCommand.Execute(new DevOpsPipeline("9", "CI", "https://x"));
        await devOps.WhenIdleAsync();
        pipelines.RunBranchChoices.Text = "develop";
        Assert.Null(pipelines.RunBranchNote);
        await pipelines.StartRunCommand.ExecuteAsync(null);
        await devOps.WhenIdleAsync();
        Assert.False(pipelines.IsRunFormOpen);
        Assert.Contains("queue 9 develop", context.Provider.Calls);
    });

    [Fact]
    public Task TheBranchTemplateIsChosenOrTypedAndSaveWaitsForAnId() => OnDispatcherAsync(async () =>
    {
        await using var context = await Context.ConnectedAsync(AzureRemote);
        var access = context.DevOps.Access;
        context.DevOps.SelectedTab = DevOpsViewModel.AccessTab;
        await context.DevOps.WhenIdleAsync();
        Assert.Contains("feature/{id}-{title}", DevOpsAccessViewModel.BranchTemplates);
        Assert.Null(access.BranchTemplateProblem);
        Assert.True(access.SaveSettingsCommand.CanExecute(null));

        access.BranchTemplate = "feature/{title}";
        Assert.Contains("must contain {id}", access.BranchTemplateProblem, StringComparison.Ordinal);
        Assert.False(access.SaveSettingsCommand.CanExecute(null));
        // Braces that are not placeholders are only a warning, as they were accepted before.
        access.BranchTemplate = "feature/{id}-{name}";
        Assert.Null(access.BranchTemplateProblem);
        Assert.Contains("{name} is not replaced", access.BranchTemplateNote, StringComparison.Ordinal);
        Assert.True(access.SaveSettingsCommand.CanExecute(null));

        access.BranchTemplate = "bugfix/{id}-{title}";
        Assert.Null(access.BranchTemplateNote);
        await access.SaveSettingsCommand.ExecuteAsync(null);
        Assert.Equal("bugfix/{id}-{title}", context.DevOps.Settings.BranchTemplate);
    });
}
