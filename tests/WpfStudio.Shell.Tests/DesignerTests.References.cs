using WpfStudio.App.Features.Designer;
using WpfStudio.Contracts;

namespace WpfStudio.Shell.Tests;

/// <summary>The view is drawn while MSBuild is asked about references, and again only when the answer names something it lacked.</summary>
public sealed partial class DesignerTests
{
    // Any build does: the fake client loads nothing, and what is beside this file counts as copied by the build.
    private static readonly string Assembly = typeof(DesignerTests).Assembly.Location;
    private static readonly PreviewReferenceSet Copied = new([new("C:/projects/Core/bin/WpfStudio.Core.dll", "WpfStudio.Core.dll")], [], []);
    private static readonly PreviewReferenceSet Vendor = new([new("C:/vendor/Vendor.Controls.dll", "Vendor.Controls.dll")], ["C:/vendor"], []);

    private sealed class ReferenceQuestions
    {
        public PreviewReferenceSet? Last { get; set; }
        public List<bool> Again { get; } = [];
        public List<TaskCompletionSource<PreviewReferenceSet>> Answers { get; } = [];
        public PreviewReferenceSource Source => new(() => Last, (again, token) =>
        {
            Again.Add(again);
            Answers.Add(new());
            return Answers[^1].Task.WaitAsync(token);
        });
    }

    private static PreviewSnapshot Failure(long version, bool lacks = true) => new(version, false, null, 0, 0, [], [new("Vendor.Controls could not be found", "Error")], LacksLibraries: lacks);

    // As the preview process does: without the vendor's folder it draws what it can, and says that something was missing.
    private static Task<PreviewSnapshot> DrawWithVendor(PreviewRequest request) =>
        Task.FromResult(Snapshot(request.Version) with { LacksLibraries = !ReferenceEquals(request.References, Vendor) });

    private static Task OpenAsync(DesignerViewModel model, ReferenceQuestions questions) =>
        model.OpenAsync(Document("view.xaml"), Assembly, Path.GetDirectoryName(Assembly), references: questions.Source);

    [Fact]
    public async Task AViewIsDrawnBeforeItsReferencesAreKnownAndNotAgainWhenTheBuildHasThem()
    {
        var client = new FakePreview();
        var questions = new ReferenceQuestions();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        await OpenAsync(model, questions);
        Assert.True(model.IsCurrent);
        Assert.False(model.IsBusy);
        Assert.Null(Assert.Single(client.Requests).References);

        questions.Answers[0].SetResult(Copied with { Warnings = ["Shared.csproj could not be resolved"] });
        await UntilAsync(() => model.Status.Contains("Shared.csproj", StringComparison.Ordinal));
        Assert.Single(client.Requests);
        Assert.True(model.IsCurrent);
    }

    [Fact]
    public async Task AViewDrawnWithoutALibraryIsDrawnAgainOnceItIsNamed()
    {
        var client = new FakePreview { Render = DrawWithVendor };
        var questions = new ReferenceQuestions();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        await OpenAsync(model, questions);

        questions.Answers[0].SetResult(Vendor);
        await UntilAsync(() => client.Requests.Count == 2 && model.IsCurrent);
        Assert.Same(Vendor, client.Requests[1].References);
        Assert.Single(questions.Again);
    }

    [Fact]
    public async Task AViewThatLackedNothingIsNotDrawnAgainForLibrariesItDidNotLookFor()
    {
        // An installed control suite's folder holds hundreds of libraries, and most views need none that the build did not copy.
        var client = new FakePreview();
        var questions = new ReferenceQuestions();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        await OpenAsync(model, questions);
        questions.Answers[0].SetResult(Vendor with { Warnings = ["Shared.csproj could not be resolved"] });
        await UntilAsync(() => model.Status.Contains("Shared.csproj", StringComparison.Ordinal));
        Assert.Single(client.Requests);
        Assert.True(model.IsCurrent);
        Assert.False(model.IsBusy);
    }

    [Fact]
    public async Task AViewIsDrawnAgainForResourcesInAnotherLanguage()
    {
        // Nothing says that they were missed.
        var client = new FakePreview();
        var questions = new ReferenceQuestions();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        await OpenAsync(model, questions);
        var localized = Vendor with { Assemblies = [.. Vendor.Assemblies, new("C:/vendor/de/Vendor.Controls.resources.dll", "de/Vendor.Controls.resources.dll")] };
        questions.Answers[0].SetResult(localized);
        await UntilAsync(() => client.Requests.Count == 2 && model.IsCurrent);
        Assert.Same(localized, client.Requests[1].References);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFolderCountsOnlyForLibrariesTheBuildDoesNotHave(bool hasAnother)
    {
        string folder = Directory.CreateTempSubdirectory("WpfStudio.HintPath.").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, Path.GetFileName(Assembly)), "another copy");
            if (hasAnother) File.WriteAllText(Path.Combine(folder, "Vendor.Extra.dll"), "what the view lacks, perhaps");
            var client = new FakePreview { Render = request => Task.FromResult(Snapshot(request.Version) with { LacksLibraries = true }) };
            var questions = new ReferenceQuestions();
            await using var model = new DesignerViewModel(client, new InlineDispatcher());
            await OpenAsync(model, questions);
            questions.Answers[0].SetResult(new([], [folder], ["Shared.csproj could not be resolved"]));
            await UntilAsync(() => model.IsCurrent && model.Status.Contains("Shared.csproj", StringComparison.Ordinal));
            Assert.Equal(hasAnother ? 2 : 1, client.Requests.Count);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task AFailureThatHasNothingToDoWithLibrariesIsShownAtOnce()
    {
        var client = new FakePreview { Render = request => Task.FromResult(Failure(request.Version, lacks: false)) };
        var questions = new ReferenceQuestions();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        await OpenAsync(model, questions);
        Assert.False(questions.Answers[0].Task.IsCompleted);
        Assert.False(model.IsBusy);
        Assert.Contains(model.Diagnostics, diagnostic => diagnostic.Severity == "Error");
        Assert.Single(client.Requests);
    }

    [Fact]
    public async Task AnAnswerThatComesWhileTheViewIsDrawnIsAppliedAfterwards()
    {
        var client = new FakePreview();
        var drawing = new TaskCompletionSource<PreviewSnapshot>();
        client.Render = request => client.Requests.Count == 1 ? drawing.Task : DrawWithVendor(request);
        var questions = new ReferenceQuestions();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        var opening = OpenAsync(model, questions);
        await UntilAsync(() => client.Requests.Count == 1);
        questions.Answers[0].SetResult(Vendor);
        drawing.SetResult(Snapshot(client.Requests[0].Version) with { LacksLibraries = true });
        await opening;
        await UntilAsync(() => client.Requests.Count == 2 && model.IsCurrent);
        Assert.Same(Vendor, client.Requests[1].References);
    }

    [Theory]
    [InlineData(false)]
    // The library was added to the project since MSBuild was last asked.
    [InlineData(true)]
    public async Task AFailureForWantOfALibraryIsNotShownWhileItsNameIsOnTheWay(bool answeredBefore)
    {
        var client = new FakePreview();
        client.Render = request => Task.FromResult(ReferenceEquals(request.References, Vendor) ? Snapshot(request.Version) : Failure(request.Version));
        var questions = new ReferenceQuestions { Last = answeredBefore ? Copied : null };
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        var opening = OpenAsync(model, questions);
        await UntilAsync(() => model.Status.StartsWith("Resolving", StringComparison.Ordinal));
        Assert.True(model.IsBusy);
        Assert.Empty(model.Diagnostics);

        questions.Answers[0].SetResult(Vendor);
        await opening;
        Assert.True(model.IsCurrent);
        Assert.Equal(2, client.Requests.Count);
        Assert.DoesNotContain(model.Diagnostics, diagnostic => diagnostic.Severity == "Error");
    }

    [Fact]
    public async Task WhatWasLastKnownIsUsedAtOnceAndRefreshAsksAgain()
    {
        var client = new FakePreview();
        var questions = new ReferenceQuestions { Last = Vendor };
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        await OpenAsync(model, questions);
        Assert.Same(Vendor, Assert.Single(client.Requests).References);
        questions.Answers[0].SetResult(Vendor with { });

        await model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal([false, true], questions.Again);
        Assert.Equal(2, client.Requests.Count);
        // The first question was withdrawn with the first drawing. This answer drops the library.
        questions.Answers[1].SetResult(Copied);
        await UntilAsync(() => client.Requests.Count == 3 && model.IsCurrent);
        Assert.Same(Copied, client.Requests[2].References);
    }

    [Fact]
    public async Task ACompiledViewWaitsForItsReferencesBecauseItRunsTheProjectsCode()
    {
        var client = new FakePreview();
        var questions = new ReferenceQuestions();
        await using var model = new DesignerViewModel(client, new InlineDispatcher());
        await OpenAsync(model, questions);
        questions.Answers[0].SetResult(Copied);
        model.Mode = PreviewMode.Compiled;
        int drawn = client.Requests.Count;
        var refresh = model.RefreshCommand.ExecuteAsync(null);
        await UntilAsync(() => model.Status.StartsWith("Resolving", StringComparison.Ordinal));
        Assert.Equal(drawn, client.Requests.Count);

        questions.Answers[^1].SetResult(Vendor);
        await refresh;
        Assert.Same(Vendor, client.Requests[^1].References);
        Assert.Equal(drawn + 1, client.Requests.Count);
        Assert.False(questions.Again[^1]);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition()) await Task.Delay(10, limit.Token);
    }
}
