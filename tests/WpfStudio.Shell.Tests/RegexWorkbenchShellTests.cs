using System.Text.RegularExpressions;
using System.Windows.Threading;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.RegexWorkbench;
using WpfStudio.App.Services;
using WpfStudio.App.ViewModels;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Text.RegexWorkbench;
using WpfStudio.Workspace;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The regular expression workbench as the user meets it: typing lists matches and groups, an invalid pattern says why,
/// replace and split, the timeout message, copying and inserting the C# code (one undo step), opening the literal at the
/// caret, and what is remembered per workspace.
/// </summary>
public sealed class RegexWorkbenchShellTests
{
    private sealed class Host : IRegexWorkbenchHost, IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "WpfStudio-RegexWorkbench-" + Guid.NewGuid().ToString("N"));
        public string? WorkspacePath { get; set; }
        public EditorViewModel? ActiveEditor { get; set; }
        public string DataDirectory => Path.Combine(Root, "state");
        public CancellationToken Lifetime => CancellationToken.None;
        public string Status { get; private set; } = "";
        public int OverlayChanges { get; private set; }
        public void ShowStatus(string status) => Status = status;
        public void RegexWorkbenchOverlayChanged() => OverlayChanges++;

        public void Dispose()
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }

    private static async Task<RegexWorkbenchViewModel> OpenAsync(Host host, FakeDesktop? clipboard = null)
    {
        var workbench = new RegexWorkbenchViewModel(host, clipboard ?? new FakeDesktop()) { Debounce = TimeSpan.Zero };
        await workbench.OpenAsync();
        await workbench.Evaluation;
        return workbench;
    }

    private static async Task TypeAsync(RegexWorkbenchViewModel workbench, Action change)
    {
        change();
        await workbench.Evaluation;
    }

    [Fact]
    public async Task TypingAPatternListsTheMatchesAndTheirGroups()
    {
        using var host = new Host();
        var workbench = await OpenAsync(host);
        Assert.True(workbench.IsOpen);
        Assert.Equal(1, host.OverlayChanges);
        await TypeAsync(workbench, () => workbench.Sample = "Released 2024-05 and 1999-12.");
        await TypeAsync(workbench, () => workbench.Pattern = @"(?<year>\d{4})-(\d\d)");

        Assert.True(workbench.IsPatternValid);
        Assert.Equal("Valid pattern with 2 groups.", workbench.PatternStatus);
        Assert.Equal(["2024-05", "1999-12"], workbench.Matches.Select(match => match.Value));
        Assert.StartsWith("2 matches in ", workbench.Summary, StringComparison.Ordinal);
        Assert.Equal(2, workbench.Highlights.Count);
        Assert.Contains(workbench.Explanation, row => row.Text == "a group named `year`: exactly 4 of: a digit");

        // Selecting a match selects its text in the sample, and lists its groups; selecting a group selects the group's text.
        var selections = new List<(int Start, int Length)>();
        workbench.SampleSelectionRequested += (start, length) => selections.Add((start, length));
        workbench.SelectedMatch = workbench.Matches[1];
        Assert.Equal((21, 7), selections[^1]);
        Assert.Equal(["1", "year (2)"], workbench.SelectedMatch.Groups.Select(group => group.Label));
        workbench.SelectedGroup = workbench.SelectedMatch.Groups[1];
        Assert.Equal((21, 4), selections[^1]);
        Assert.Single(workbench.Highlights, highlight => highlight.Selected && highlight.Start == 21);

        // Typing on keeps the same match selected without moving the sample's selection.
        var count = selections.Count;
        await TypeAsync(workbench, () => workbench.Pattern = @"(?<year>\d{4})-(\d\d)\b");
        Assert.Equal(2, workbench.SelectedMatch?.Number);
        Assert.Equal(count, selections.Count);
    }

    [Fact]
    public async Task AnInvalidPatternShowsTheEnginesMessageAndNoMatches()
    {
        using var host = new Host();
        var workbench = await OpenAsync(host);
        await TypeAsync(workbench, () => workbench.Sample = "abc");
        await TypeAsync(workbench, () => workbench.Pattern = "a");
        Assert.Single(workbench.Matches);
        await TypeAsync(workbench, () => workbench.Pattern = "a(b");
        Assert.False(workbench.IsPatternValid);
        Assert.Contains("Not enough )'s", workbench.PatternStatus, StringComparison.Ordinal);
        Assert.Equal(3, workbench.ErrorOffset);
        Assert.Empty(workbench.Matches);
        Assert.Empty(workbench.Highlights);
    }

    [Fact]
    public async Task ReplaceAndSplitFollowTheirTabs()
    {
        using var host = new Host();
        var workbench = await OpenAsync(host);
        await TypeAsync(workbench, () => workbench.Sample = "a1b22c");
        await TypeAsync(workbench, () => workbench.Pattern = @"\d+");
        await TypeAsync(workbench, () => workbench.SelectedTab = RegexWorkbenchViewModel.ReplaceTab);
        await TypeAsync(workbench, () => workbench.Replacement = "[$&]");
        Assert.Equal("a[1]b[22]c", workbench.ReplaceResult);
        await TypeAsync(workbench, () => workbench.SelectedTab = RegexWorkbenchViewModel.SplitTab);
        Assert.Equal(["a", "b", "c"], workbench.SplitPieces.Select(piece => piece.Value));
        Assert.Equal("3 pieces", workbench.SplitSummary);
    }

    [Fact]
    public async Task ACatastrophicPatternTimesOutAndSaysSo()
    {
        using var host = new Host();
        var workbench = await OpenAsync(host);
        workbench.SelectedTimeout = workbench.TimeoutChoices[0];
        await TypeAsync(workbench, () => workbench.Sample = new string('a', 40) + "!");
        await TypeAsync(workbench, () => workbench.Pattern = "^(a+)+$");
        Assert.StartsWith("Timed out after 0.5 s: catastrophic backtracking is likely.", workbench.Problem, StringComparison.Ordinal);
        Assert.False(workbench.IsEvaluating);
        // NonBacktracking takes the same pattern in its stride.
        await TypeAsync(workbench, () => workbench.Options.Single(option => option.Flag == RegexOptions.NonBacktracking).IsChecked = true);
        Assert.Null(workbench.Problem);
        Assert.StartsWith("No matches", workbench.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OptionsThatCannotApplyAreDisabledWithTheReasonAndComeBack()
    {
        using var host = new Host();
        var workbench = await OpenAsync(host);
        var nonBacktracking = workbench.Options.Single(option => option.Flag == RegexOptions.NonBacktracking);
        nonBacktracking.IsChecked = true;
        await TypeAsync(workbench, () => workbench.Pattern = @"(a)\1");
        Assert.False(nonBacktracking.IsEnabled);
        Assert.False(nonBacktracking.IsChecked);
        Assert.Contains("backreference", nonBacktracking.ToolTip, StringComparison.Ordinal);
        Assert.Equal(RegexOptions.None, workbench.EffectiveOptions);
        await TypeAsync(workbench, () => workbench.Pattern = "(a)");
        Assert.True(nonBacktracking.IsChecked);
        Assert.Equal(RegexOptions.NonBacktracking, workbench.EffectiveOptions);
        await TypeAsync(workbench, () => workbench.Options.Single(option => option.Flag == RegexOptions.ECMAScript).IsChecked = true);
        Assert.Equal("ECMAScript can only be combined with IgnoreCase, Multiline and CultureInvariant.", nonBacktracking.DisabledReason);
        Assert.Equal(RegexOptions.ECMAScript, workbench.EffectiveOptions);
    }

    [Fact]
    public async Task TheCodeFollowsTheFormAndIsCopied()
    {
        using var host = new Host();
        var clipboard = new FakeDesktop();
        var workbench = await OpenAsync(host, clipboard);
        await TypeAsync(workbench, () => workbench.Options.Single(option => option.Flag == RegexOptions.IgnoreCase).IsChecked = true);
        await TypeAsync(workbench, () => workbench.Pattern = @"\d+");
        Assert.Equal("[GeneratedRegex(@\"\\d+\", RegexOptions.IgnoreCase)]\nprivate static partial Regex MyPattern();", workbench.Code);
        workbench.SelectedCodeForm = workbench.CodeForms.Single(form => form.Form == RegexWorkbenchCodeForm.IsMatch);
        Assert.Equal("Regex.IsMatch(input, @\"\\d+\", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2))", workbench.Code);
        workbench.CopyCommand.Execute(null);
        Assert.Equal(workbench.Code, Assert.Single(clipboard.Copied));
        Assert.Equal("Copied the C# code.", workbench.Notice);
        clipboard.ClipboardBusy = true;
        workbench.CopyCommand.Execute(null);
        Assert.StartsWith("The clipboard is in use", workbench.Notice, StringComparison.Ordinal);
    }

    [Fact]
    public Task InsertAtCaretIsOneUndoStepWithTheUsingDirective() => OnDispatcherAsync(async () =>
    {
        await using var client = new WorkspaceClient();
        const string source = "using System;\n\nclass A\n{\n    \n}\n";
        var state = new DocumentState(Path.Combine(Path.GetTempPath(), "RegexInsert.cs"), source);
        using var model = new EditorViewModel(state, client, new XamlCompletionService(), new InlineDispatcher(), _ => { });
        var surface = new EditorSurface { ViewModel = model };
        var caret = source.IndexOf("    \n}", StringComparison.Ordinal) + 4;
        surface.CaretOffset = caret;
        state.CaretOffset = caret;
        using var host = new Host { ActiveEditor = model };
        var workbench = await OpenAsync(host);
        Assert.True(workbench.InsertAtCaretCommand.CanExecute(null));
        await TypeAsync(workbench, () => workbench.Pattern = @"\d+");
        workbench.InsertAtCaretCommand.Execute(null);

        var text = state.Content.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Equal("using System;\nusing System.Text.RegularExpressions;\n\nclass A\n{\n    [GeneratedRegex(@\"\\d+\")]\n    private static partial Regex MyPattern();\n}\n", text);
        Assert.False(workbench.IsOpen);
        Assert.StartsWith("Inserted the [GeneratedRegex] partial method in RegexInsert.cs", host.Status, StringComparison.Ordinal);
        surface.Undo();
        Assert.Equal(source, state.Content.Replace("\r\n", "\n", StringComparison.Ordinal));
    });

    [Fact]
    public async Task InsertNeedsAnEditableCSharpEditor()
    {
        using var host = new Host();
        var workbench = await OpenAsync(host);
        Assert.False(workbench.InsertAtCaretCommand.CanExecute(null));
    }

    [Fact]
    public async Task SavedExpressionsAndTheLastPatternAreRememberedPerWorkspace()
    {
        using var host = new Host { WorkspacePath = Path.Combine(Path.GetTempPath(), "Some Solution", "App.sln") };
        var workbench = await OpenAsync(host);
        await TypeAsync(workbench, () => workbench.Pattern = @"\d{4}");
        await TypeAsync(workbench, () => workbench.Sample = "1999");
        workbench.Options.Single(option => option.Flag == RegexOptions.Multiline).IsChecked = true;
        workbench.SaveName = "year";
        await workbench.SaveExpressionCommand.ExecuteAsync(null);
        Assert.Equal("Saved \u201Cyear\u201D.", workbench.Notice);
        await TypeAsync(workbench, () => workbench.Pattern = "later");
        await workbench.CloseCommand.ExecuteAsync(null);
        Assert.False(workbench.IsOpen);

        // A new session of the same workspace finds both; another workspace starts empty.
        var again = await OpenAsync(host);
        Assert.Equal("later", again.Pattern);
        Assert.Equal("1999", again.Sample);
        Assert.Equal(RegexOptions.Multiline, again.ChosenOptions);
        var saved = Assert.Single(again.Saved);
        Assert.Equal(("year", @"\d{4}"), (saved.Name, saved.Pattern));
        again.SelectedSaved = saved;
        await again.Evaluation;
        Assert.Equal(@"\d{4}", again.Pattern);
        Assert.Single(again.Matches);
        await again.DeleteExpressionCommand.ExecuteAsync(null);
        Assert.Empty(again.Saved);
        await again.CloseCommand.ExecuteAsync(null);

        host.WorkspacePath = Path.Combine(Path.GetTempPath(), "Other", "Other.sln");
        var other = await OpenAsync(host);
        Assert.Equal("", other.Pattern);
        Assert.Empty(other.Saved);
    }

    // ------------------------------------------------------------------ Through the shell

    [Fact]
    public async Task ThePaletteOffersTheWorkbenchAndTheLiteralAtTheCaret()
    {
        await using var test = new ShellTestContext();
        test.Shell.CommandPaletteCommand.Execute(null);
        test.Shell.Palette.Query = ">regular";
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Regular expression workbench" && entry.Category == "Tools");
        Assert.Contains(test.Shell.Palette.Results, entry => entry.Label == "Open the regular expression at the caret in the workbench" && entry.Category == "Tools");
        test.Shell.Palette.CloseCommand.Execute(null);
        await test.Shell.OpenRegexWorkbenchCommand.ExecuteAsync(null);
        Assert.True(test.Shell.RegexWorkbench.IsOpen);
        Assert.True(test.Shell.Designer.IsOverlayOpen);
        await test.Shell.RegexWorkbench.CloseCommand.ExecuteAsync(null);
        Assert.False(test.Shell.Designer.IsOverlayOpen);
    }

    [Fact]
    public async Task OpeningFromALiteralAtTheCaretFillsThePatternAndOptions()
    {
        await using var test = new ShellTestContext();
        const string code = "using System.Text.RegularExpressions;\n\npartial class Parser\n{\n    [GeneratedRegex(@\"^(?<key>\\w+)\\s*=\", RegexOptions.IgnoreCase | RegexOptions.Multiline)]\n    private static partial Regex Setting();\n}\n";
        var path = await test.CreateFileAsync("Parser.cs", code);
        await test.Shell.OpenDocumentAsync(path);
        var editor = test.Shell.ActiveDocument!;
        editor.State.CaretOffset = code.IndexOf("key", StringComparison.Ordinal);
        await test.Shell.OpenRegexAtCaretCommand.ExecuteAsync(null);

        var workbench = test.Shell.RegexWorkbench;
        Assert.True(workbench.IsOpen);
        Assert.Equal(@"^(?<key>\w+)\s*=", workbench.Pattern);
        Assert.Equal(RegexOptions.IgnoreCase | RegexOptions.Multiline, workbench.ChosenOptions);
        await workbench.Evaluation;
        Assert.True(workbench.IsPatternValid);
        Assert.Equal("Opened the pattern from Parser.cs.", workbench.Notice);
        await workbench.CloseCommand.ExecuteAsync(null);

        // Outside a literal the status bar says so and the workbench stays closed.
        editor.State.CaretOffset = code.IndexOf("partial class", StringComparison.Ordinal) + 2;
        await test.Shell.OpenRegexAtCaretCommand.ExecuteAsync(null);
        Assert.False(workbench.IsOpen);
        Assert.Equal("The caret is not in a string literal. Put it inside the pattern's quotes and try again.", test.Shell.Status);
    }

    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    await action();
                    completion.SetResult();
                }
                catch (Exception exception)
                {
                    completion.SetException(exception);
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(1));
    }
}
