using System.Windows.Threading;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Debugging;

namespace WpfStudio.Runtime.Tests;

/// <summary>The view model against the scripted adapter process, so the paused-state flow is covered where netcoredbg is not installed.</summary>
[Collection(AdapterRun.Collection)]
public sealed partial class DebuggerFlowTests
{
    private readonly WeakReferenceMessenger _messenger = new();
    private const string Source = @"C:\src\Program.cs";
    private const string Workspace = @"C:\src";

    [Fact]
    public Task AStopFillsThreadsFramesLocalsAndWatches() => WithAttachedModelAsync("debug-step", async model =>
    {
        await Until(() => model.Watches.Count == 1 && model.Watches[0].Type == "int");
        Assert.True(model.IsStopped);
        Assert.True(model.IsActive);
        Assert.Equal("Paused · step", model.Status);
        Assert.Equal("", model.Error);
        Assert.Equal(["Main Thread", "Worker"], model.Threads.Select(thread => thread.Name));
        Assert.Equal(7, model.SelectedThread?.Id);
        Assert.Equal([new DebugFrame(1, "Program.Main", Source, 12), new DebugFrame(2, "[External Code]", null, 0)], model.Frames);
        Assert.Equal(1, model.SelectedFrame?.Id);
        Assert.Equal(["answer", "items"], model.Locals.Select(local => local.Name));
        Assert.Equal("value of a", model.Watches[0].Value);
        Assert.Equal("", model.ExceptionDetails);
    });

    [Fact]
    public Task SelectingAFrameRequestsItsSourceOnlyWhenItHasOne() => WithAttachedModelAsync("debug-step", async model =>
    {
        var requested = new List<(string Path, int Line)>();
        _messenger.Register<DebuggerSourceMessage>(this, (_, source) => requested.Add((source.Path, source.Line)));
        await Until(() => model.Frames.Count == 2 && model.Locals.Count == 2);
        requested.Clear();
        model.SelectedFrame = model.Frames[1];
        Assert.Empty(requested);
        model.SelectedFrame = model.Frames[0];
        Assert.Equal((Source, 12), Assert.Single(requested));
    });

    [Fact]
    public Task AppliedBreakpointsTakeTheAdaptersIdAndResolvedLine() => WithAttachedModelAsync("debug-step", async model =>
    {
        var breakpoint = model.Breakpoints.Single();
        await Until(() => breakpoint.Status == "Bound");
        await Until(() => breakpoint.AdapterId == 100);
        Assert.Equal(13, breakpoint.BoundLine);
        Assert.Equal(Source, breakpoint.Path);
    });

    [Fact]
    public Task ABreakpointMovedByAnEditIsStillAskedForWhereTheProgramHasIt() => WithAttachedModelAsync("debug-step", async model =>
    {
        var breakpoint = model.Breakpoints.Single();
        await Until(() => breakpoint.BoundLine == 13);
        var text = string.Join("\n", Enumerable.Range(1, 20));
        Assert.True(model.FollowEdit(Source, text, "new\nlines\n" + text));
        Assert.Equal((14, 15), (breakpoint.Line, breakpoint.BoundLine));

        // Asked again, as after any change to the file's breakpoints, the adapter binds the same place.
        breakpoint.BoundLine = null;
        await model.ApplyBreakpointsCommand.ExecuteAsync(null);
        await Until(() => breakpoint.BoundLine is not null);
        Assert.Equal((14, 15, 13), (breakpoint.Line, breakpoint.BoundLine, breakpoint.BoundProgramLine));
    });

    [Fact]
    public Task WhatIsAskedOfAnEditedFileIsAskedForWhereTheProgramHasIt() => WithAttachedModelAsync("debug-parity", async model =>
    {
        await Until(() => model.IsStopped && model.SelectedFrame is not null);
        var shown = new List<(string Path, int Line)>();
        _messenger.Register<DebuggerSourceMessage>(this, (_, source) => shown.Add((source.Path, source.Line)));
        var text = string.Join("\n", Enumerable.Range(1, 40));
        model.FollowEdit(Source, text, "new\nlines\n" + text);

        // Line 22 of the text is line 20 of the program, which is where it stops, and what the editor shows is line 22 again.
        Assert.True(await model.RunToCursorAsync(Source, 22));
        await Until(() => model.Status == "Paused · reached line 22");
        await Until(() => shown.Count > 0);
        await Until(() => model.Output.Contains("{\"line\":20,\"condition\":\"\"}", StringComparison.Ordinal));
        Assert.Equal((Source, model.Frames[0].Line + 2), shown[^1]);

        await model.ToggleBreakpointAsync(Source, 32);
        var added = model.Breakpoints.Single(item => item.Line == 32);
        Assert.Equal(30, added.ProgramLine);
        await Until(() => model.Output.Contains("{\"line\":30,\"condition\":\"\"}", StringComparison.Ordinal));

        await model.StopCommand.ExecuteAsync(null);
        await Until(() => !model.IsActive);
        Assert.Equal((32, 20), (added.ProgramLine, model.TextLineOf(Source, 20)));
    });

    [Fact]
    public Task AnEditWhileTheProgramIsBuiltIsNotInIt() => WithAttachedModelAsync("debug-step", async model =>
    {
        await model.StopCommand.ExecuteAsync(null);
        await Until(() => !model.IsActive);
        var breakpoint = model.Breakpoints.Single();
        var text = string.Join("\n", Enumerable.Range(1, 20));
        using (model.BeginProgram())
        {
            Assert.True(model.FollowEdit(Source, text, "new\nlines\n" + text));
            Assert.Equal((14, 12), (breakpoint.Line, breakpoint.ProgramLine));
            await model.AttachToAsync(Environment.ProcessId);
            await Until(() => breakpoint.BoundLine is not null);
            Assert.Equal((14, 13), (breakpoint.Line, breakpoint.BoundProgramLine));
        }
        Assert.Equal(12, breakpoint.ProgramLine);
        await model.StopCommand.ExecuteAsync(null);
        await Until(() => !model.IsActive);
        Assert.Equal(14, breakpoint.ProgramLine);

        // A build that fails leaves nothing behind.
        using (model.BeginProgram()) model.FollowEdit(Source, text, "more\n" + text);
        Assert.Equal((15, 15), (breakpoint.Line, breakpoint.ProgramLine));
    });

    [Fact]
    public Task PinnedExpressionsAreEvaluatedInTheFrame() => WithAttachedModelAsync("debug-step", async model =>
    {
        await Until(() => model.SelectedFrame is not null);
        Assert.False(model.ClearPinnedCommand.CanExecute(null));
        Assert.True(await model.TogglePinAsync(Source, 12, " x "));
        Assert.True(model.IsPinned(Source, 12, "x"));
        var values = await model.ReadPinnedAsync(model.SelectedFrame!, ["x", "y", "x"]);
        Assert.Equal([("x", "value of x"), ("y", "value of y")], values!.Select(value => (value.Key, value.Value)));
        Assert.False(await model.TogglePinAsync(Source, 12, "x"));
        Assert.Empty(model.PinnedIn(Source));
    });

    [Fact]
    public Task VariablesExpandInPagesOfTwoHundred() => WithAttachedModelAsync("debug-step", async model =>
    {
        await Until(() => model.Locals.Count == 2);
        var answer = model.Locals[0];
        Assert.Equal(("42", "int", 0), (answer.Value, answer.Type, answer.Reference));
        Assert.Empty(answer.Children);
        var items = model.Locals[1];
        Assert.Equal("Expand to load", Assert.Single(items.Children).Name);
        items.IsExpanded = true;
        await Until(() => items.Children.Count == 201);
        Assert.Equal("[0]", items.Children[0].Name);
        Assert.Equal("398", items.Children[199].Value);
        var next = items.Children[200];
        Assert.Equal(("Next 200 values…", "Expand to load"), (next.Name, next.Value));
        next.IsExpanded = true;
        await Until(() => next.Children.Count == 5);
        Assert.Equal("[204]", next.Children[4].Name);
    });

    [Fact]
    public Task AnExceptionStopShowsItsDetails() => WithAttachedModelAsync("debug-exception", async model =>
    {
        await Until(() => model.ExceptionDetails.Length > 0);
        Assert.Equal("System.Exception\nboom\n{\"message\":\"boom\"}", model.ExceptionDetails);
        Assert.Equal("Paused · exception", model.Status);
    });

    [Fact]
    public Task DataTipsDescribeTheValueAndAreEmptyWhenNotPaused() => WithAttachedModelAsync("debug-step", async model =>
    {
        Assert.Null(await new DebuggerViewModel(new DebugSession(), new DispatcherPost(Dispatcher.CurrentDispatcher), new NoDebugAdapter(), _messenger).EvaluateDataTipAsync("x"));
        await Until(() => model.SelectedFrame is not null);
        Assert.Equal("x = value of x  (int)", await model.EvaluateDataTipAsync("x"));
    });

    [Fact]
    public Task HitCountsResumeUntilTheConditionIsMet() => WithAttachedModelAsync("debug-breakpoint", async model =>
    {
        var breakpoint = model.Breakpoints.Single();
        await Until(() => model.IsStopped);
        Assert.Equal(2, breakpoint.HitCount);
        Assert.Equal("Paused · breakpoint", model.Status);
    }, breakpoint => breakpoint.HitCondition = "2");

    [Fact]
    public Task TracepointsLogAndResumeWithoutPausing() => WithAttachedModelAsync("debug-breakpoint", async model =>
    {
        var breakpoint = model.Breakpoints.Single();
        await Until(() => model.IsStopped);
        await Until(() => model.Output.Contains("hit 2", StringComparison.Ordinal));
        Assert.Equal(2, breakpoint.HitCount);
        Assert.Equal("Paused · step", model.Status);
        Assert.Contains("value of answer in Program.Main at Program.cs(12) on 7 hit 1", model.Output);
    }, breakpoint => breakpoint.LogMessage = "{answer} in $FUNCTION at $FILEPOS on $TID hit $HITCOUNT");

    [Fact]
    public Task AdapterEventsReachOutputAndBreakpoints() => WithAttachedModelAsync("debug-events", async model =>
    {
        var breakpoint = model.Breakpoints.Single();
        await Until(() => model.Output.Contains("hello from the debuggee", StringComparison.Ordinal));
        await Until(() => model.SelectedFrame is not null && breakpoint.AdapterId == 100);
        Assert.Equal("Paused · pause", model.Status);
        await model.EvaluateDataTipAsync("send-breakpoint-change");
        await Until(() => breakpoint.Status == "moved away");
        Assert.Equal(40, breakpoint.BoundLine);
    });

    [Fact]
    public Task ClearingOutputEmptiesTheShownText() => WithAttachedModelAsync("debug-events", async model =>
    {
        await Until(() => model.Output.Length > 0);
        model.ClearOutputCommand.Execute(null);
        Assert.Empty(model.Output);
    });

    [Fact]
    public Task AnAdapterThatOmitsFieldsStillPauses() => WithAttachedModelAsync("partial", async model =>
    {
        await Until(() => model.Watches.Count == 1 && model.Watches[0].Value == "");
        Assert.True(model.IsStopped);
        Assert.Equal("Paused · breakpoint", model.Status);
        Assert.Equal("", model.Error);
        Assert.Equal(new DebugThread(7, ""), Assert.Single(model.Threads));
        Assert.Equal(new DebugFrame(1, "", null, 0), Assert.Single(model.Frames));
        Assert.Equal("x", Assert.Single(model.Locals).Name);
        await Until(() => model.Breakpoints.Single().Status != "Pending");
        var breakpoint = model.Breakpoints.Single();
        Assert.Equal(("Unbound · symbols not loaded", null, null), (breakpoint.Status, breakpoint.AdapterId, breakpoint.BoundLine));
    });

    [Fact]
    public Task AnAdapterThatSendsTheWrongKindsStillPauses() => WithAttachedModelAsync("malformed", async model =>
    {
        await Until(() => model.ExceptionDetails.Length > 0);
        Assert.True(model.IsStopped);
        Assert.Equal("Paused · exception", model.Status);
        Assert.Equal("", model.Error);
        Assert.Equal(["9", "Main"], model.Threads.Select(thread => thread.Name));
        Assert.Empty(model.Frames);
        Assert.Equal("\n", model.ExceptionDetails);
    });

    [Fact]
    public Task EventsAndResponsesWithoutABodyStillPause() => WithAttachedModelAsync("no-body-events", async model =>
    {
        await Until(() => model.IsStopped);
        Assert.Equal("Paused · breakpoint", model.Status);
        await Until(() => model.SelectedThread is null);
        Assert.Empty(model.Threads);
        Assert.Equal("", model.Error);
        Assert.Equal("Pending", model.Breakpoints.Single().Status);
    });

    [Fact]
    public Task AnAdapterThatEndsDuringAttachLeavesTheSessionEnded() => WithAttachedModelAsync("debug-terminate-starting", model =>
    {
        AssertSessionEnded(model);
        return Task.CompletedTask;
    });

    [Fact]
    public Task AnAdapterThatEndsDuringLaunchLeavesTheSessionEnded() => WithAttachedModelAsync("debug-terminate-starting", model =>
    {
        AssertSessionEnded(model);
        return Task.CompletedTask;
    }, start: model => model.LaunchAsync(new DebugLaunchConfiguration(@"C:\src\App.exe", @"C:\src")));

    [Fact]
    public async Task OverlappingBreakpointTogglesLeaveTheNewestStateOnDisk()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio-DebuggerFlow-" + Guid.NewGuid().ToString("N"));
        TaskCompletionSource? hold = null;
        var store = new BreakpointStore(directory)
        {
            WriteFile = async (path, text) =>
            {
                if (Interlocked.Exchange(ref hold, null) is { } held) await held.Task;
                await File.WriteAllTextAsync(path, text);
            }
        };
        try
        {
            await WithAttachedModelAsync("debug-step", async model =>
            {
                var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                hold = release;
                var older = model.ToggleBreakpointAsync(Source, 20);
                var newer = model.ToggleBreakpointAsync(Source, 21);
                // Unserialized, the newer save finishes here and the older one then moves over it.
                await Task.WhenAny(newer, Task.Delay(300));
                release.SetResult();
                await Task.WhenAll(older, newer);
                Assert.Equal("", model.Error);
            }, store: store);
            var saved = new BreakpointStore(directory);
            await saved.LoadAsync(Workspace);
            Assert.Equal([12, 20, 21], saved.Breakpoints.Select(item => item.Line));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public Task ABreakpointChangeSeenBeforeTheAnswerIsNotLost() => WithAttachedModelAsync("debug-change-before-answer", model =>
    {
        var breakpoint = model.Breakpoints.Single();
        Assert.Equal(("moved away", 100, 40), (breakpoint.Status, breakpoint.AdapterId, breakpoint.BoundLine));
        return Task.CompletedTask;
    });

    [Fact]
    public Task ABreakpointChangeThatOvertakesTheAnswerIsNotOverwritten() => WithAttachedModelAsync("debug-change-after-answer", async model =>
    {
        var breakpoint = model.Breakpoints.Single();
        var applying = model.ApplyBreakpointsCommand.ExecuteAsync(null);
        // The answer and then the event arrive while this thread is busy. The event's post outranks the answer's continuation, so it runs first, as it can with a real adapter.
        Thread.Sleep(500);
        await applying;
        await Until(() => breakpoint.Status == "moved away");
        Assert.Equal(40, breakpoint.BoundLine);
    }, posts: DispatcherPriority.Send);

    [Fact]
    public Task ABreakpointChangeHeldWhenTheSessionEndsIsDropped() => WithAttachedModelAsync("debug-change-then-terminate", async model =>
    {
        Assert.Equal(100, model.Breakpoints.Single().AdapterId);
        await model.ApplyBreakpointsCommand.ExecuteAsync(null);
        await Until(() => model.Status == "Session ended");
        Assert.False(model.IsActive);
        Assert.Equal("Pending", model.Breakpoints.Single().Status);
    });

    [Fact]
    public Task AStopSeenBeforeContinueIsAnsweredStaysPaused() => WithAttachedModelAsync("debug-stop-before-answer", async model =>
    {
        await Until(() => model.IsStopped);
        await model.ContinueCommand.ExecuteAsync(null);
        await Until(() => model.Status == "Paused · breakpoint");
        Assert.True(model.IsStopped);
        Assert.Equal("", model.Error);
    });

    [Fact]
    public Task ATracepointHitBeforeContinueIsAnsweredLeavesTheProgramRunning() => WithAttachedModelAsync("debug-stop-before-answer", async model =>
    {
        await Until(() => model.IsStopped && model.Breakpoints.Single().AdapterId == 100);
        await model.ContinueCommand.ExecuteAsync(null);
        await Until(() => model.Output.Contains("hit 1", StringComparison.Ordinal));
        Assert.False(model.IsStopped);
        Assert.Equal("Running", model.Status);
        Assert.Equal("", model.Error);
    }, breakpoint => breakpoint.LogMessage = "hit $HITCOUNT");

    [Fact]
    public Task LaunchSendsTheChosenOptions() => WithAttachedModelAsync("debug-modules", async model =>
    {
        await Until(() => model.Output.Contains("launch ", StringComparison.Ordinal));
        Assert.Contains("launch justMyCode=False enableStepFiltering=True stopAtEntry=True", model.Output);
    }, start: model =>
    {
        model.JustMyCode = false; model.StopAtEntry = true;
        Assert.Equal(new DebugLaunchOptions(JustMyCode: false, StepFiltering: true, StopAtEntry: true), model.LaunchOptions);
        return model.LaunchAsync(new DebugLaunchConfiguration(@"C:\src\App.exe", @"C:\src"));
    });

    [Fact]
    public Task ModuleEventsAddChangeAndRemoveRows() => WithAttachedModelAsync("debug-modules", async model =>
    {
        await Until(() => model.ModuleSummary == "2 modules · 2 with symbols");
        Assert.Equal(["App.dll", "Plugin.dll"], model.Modules.Select(module => module.Name));
        // The change carried only the new symbol status; the name and path it left out are kept.
        Assert.Equal(new DebugModule("m3", "Plugin.dll", @"C:\src\bin\Plugin.dll", "Symbols loaded."), model.Modules[1]);
        model.ModuleFilter = "plug";
        Assert.Equal("Plugin.dll", Assert.Single(model.Modules).Name);
        Assert.Equal("2 modules · 2 with symbols · 1 shown", model.ModuleSummary);
        model.ModuleFilter = "";
        Assert.Equal(2, model.Modules.Count);
    }, start: model => model.LaunchAsync(new DebugLaunchConfiguration(@"C:\src\App.exe", @"C:\src")));

    [Fact]
    public Task TerminationEndsTheSession() => WithAttachedModelAsync("debug-terminate", async model =>
    {
        await model.PauseCommand.ExecuteAsync(null);
        await Until(() => model.Status == "Session ended");
        Assert.False(model.IsActive);
        Assert.False(model.IsStopped);
        Assert.Equal("Pending", model.Breakpoints.Single().Status);
        Assert.Empty(model.Threads);
    });

    [Fact]
    public Task AValueIsChangedWithSetVariableInItsScope() => WithAttachedModelAsync("debug-parity", async model =>
    {
        await Until(() => model.Locals.Count == 2);
        var answer = model.Locals[0];
        Assert.True(answer.CanEdit);
        answer.BeginEditCommand.Execute(null);
        Assert.Equal("42", answer.EditText);
        answer.EditText = "99";
        await answer.CommitEditCommand.ExecuteAsync(null);
        Assert.False(answer.IsEditing);
        Assert.Equal("", answer.EditError);
        await Until(() => model.Output.Contains("""request setVariable {"variablesReference":1000,"name":"answer","value":"99"}""", StringComparison.Ordinal));
    });

    [Fact]
    public Task ChangingAValueSaysTheFramesValuesWereReadAgain() => WithAttachedModelAsync("debug-parity", async model =>
    {
        await Until(() => model.Locals.Count == 2);
        int refreshed = 0;
        model.ValuesRefreshed += (_, _) => refreshed++;
        var answer = model.Locals[0];
        answer.BeginEditCommand.Execute(null);
        answer.EditText = "99";
        await answer.CommitEditCommand.ExecuteAsync(null);
        await Until(() => refreshed == 1); // The editor's inline values read the frame again on this.
    });

    [Fact]
    public Task AnAdapterThatDidNotAdvertiseSetVariableIsNotAskedToChangeValues() => WithAttachedModelAsync("debug-step", async model =>
    {
        await Until(() => model.Locals.Count == 2 && model.Watches.Count == 1);
        Assert.False(model.AdapterCapabilities.SetVariable);
        Assert.All(model.Locals, local => Assert.False(local.CanEdit));
        Assert.Equal(WpfStudio.Contracts.Debugging.DebugRequests.NoSetVariable, model.Locals[0].ValueToolTip);
        Assert.False(model.Watches[0].CanEdit);
        model.Locals[0].BeginEditCommand.Execute(null);
        Assert.False(model.Locals[0].IsEditing);
    });

    [Fact]
    public Task TheImmediateWindowEvaluatesAndAssignsInTheSelectedFrame() => WithAttachedModelAsync("debug-parity", async model =>
    {
        await Until(() => model.SelectedFrame is not null && model.Locals.Count == 2);
        model.ImmediateInput = "? x";
        await model.EvaluateImmediateCommand.ExecuteAsync(null);
        var printed = Assert.Single(model.ImmediateResults);
        Assert.Equal(("x", "value of x", false), (printed.Name, printed.Value, printed.IsError));
        Assert.Equal("", model.ImmediateInput);
        model.ImmediateInput = "count += 2";
        await model.EvaluateImmediateCommand.ExecuteAsync(null);
        Assert.Equal(("count", "3"), (model.ImmediateResults[1].Name, model.ImmediateResults[1].Value));
        await Until(() => model.Output.Contains("""request setExpression {"expression":"count","value":"count \u002B (2)","frameId":1}""", StringComparison.Ordinal));
        model.ImmediatePreviousCommand.Execute(null);
        Assert.Equal("count += 2", model.ImmediateInput);
        model.ImmediatePreviousCommand.Execute(null);
        Assert.Equal("? x", model.ImmediateInput);
    });

    [Fact]
    public Task AnImmediateResultFromAnEarlierStopDoesNotOpen() => WithAttachedModelAsync("debug-parity", async model =>
    {
        await Until(() => model.SelectedFrame is not null && model.Locals.Count == 2 && LocalsRequests(model.Output) > 0);
        model.ImmediateInput = "items";
        await model.EvaluateImmediateCommand.ExecuteAsync(null);
        var earlier = Assert.Single(model.ImmediateResults);
        Assert.Equal(2000, earlier.Reference);
        var localsRead = LocalsRequests(model.Output);
        // Run to cursor goes on to the next stop, and is kept safe from that stop arriving before the continue's answer.
        Assert.True(await model.RunToCursorAsync(Source, 20));
        // The locals are asked for again only after the rows are cleared, so two rows then are this stop's.
        await Until(() => model.Status == "Paused · reached line 20" && LocalsRequests(model.Output) > localsRead && model.SelectedFrame is not null && model.Locals.Count == 2);
        // The adapter may give the reference to another object at this stop, so it is not asked about it again.
        earlier.IsExpanded = true;
        await Until(() => earlier.Children.Count == 1 && earlier.Children[0].Name == "Error");
        Assert.Contains("moved on", earlier.Children[0].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("\"variablesReference\":2000", model.Output, StringComparison.Ordinal);
        // The same expression evaluated at this stop opens.
        model.ImmediateInput = "items";
        await model.EvaluateImmediateCommand.ExecuteAsync(null);
        var current = model.ImmediateResults[1];
        current.IsExpanded = true;
        await Until(() => current.Children.Count > 0 && current.Children[0].Name == "[0]");
        Assert.True(current.Children[0].CanEdit);
    });

    [Fact]
    public Task RunToCursorSendsItsOwnBreakpointAndWithdrawsItWhenReached() => WithAttachedModelAsync("debug-parity", async model =>
    {
        await Until(() => model.IsStopped && model.SelectedFrame is not null);
        Assert.True(await model.RunToCursorAsync(Source, 20));
        await Until(() => model.Status == "Paused · reached line 20");
        Assert.Null(model.RunToCursorTarget);
        await Until(() => model.Output.Contains("""{"line":12,"condition":""},{"line":20,"condition":""}""", StringComparison.Ordinal));
        Assert.Equal(12, Assert.Single(model.Breakpoints).Line);
        // Withdrawn again at the stop: the file's last request has only the user's breakpoint.
        await Until(() => LastRequest(model.Output, "setBreakpoints") is { } last && last.Contains("""{"line":12""", StringComparison.Ordinal) && !last.Contains("\"line\":20", StringComparison.Ordinal));
    });

    private static int LocalsRequests(string output) =>
        output.Split('\n').Count(line => line.StartsWith("request variables ", StringComparison.Ordinal) && line.Contains("\"variablesReference\":1000", StringComparison.Ordinal));

    private static string? LastRequest(string output, string command)
    {
        var start = output.LastIndexOf("request " + command + " ", StringComparison.Ordinal);
        if (start < 0) return null;
        var end = output.IndexOf('\n', start);
        return end < 0 ? output[start..] : output[start..end];
    }

    [Fact]
    public Task FunctionBreakpointsAndExceptionTypesAreSentBeforeTheProgramRuns() => WithAttachedModelAsync("debug-parity", async model =>
    {
        await Until(() => model.FunctionBreakpoints.Single().Status == "Bound" && model.Output.Contains("request configurationDone", StringComparison.Ordinal));
        var output = model.Output;
        var configured = output.IndexOf("request configurationDone", StringComparison.Ordinal);
        Assert.InRange(output.IndexOf("""request setFunctionBreakpoints {"breakpoints":[{"name":"Order.Save"}]}""", StringComparison.Ordinal), 0, configured);
        Assert.InRange(output.IndexOf("""request setExceptionBreakpoints {"filters":["user-unhandled"],"filterOptions":[{"filterId":"all","condition":"System.InvalidOperationException"}]}""", StringComparison.Ordinal), 0, configured);
        Assert.Equal("", model.ExceptionSettingsNote);
    }, start: async model =>
    {
        model.FunctionBreakpoints.Add(new FunctionBreakpointViewModel { Name = "Order.Save" });
        model.ExceptionTypeInput = "System.InvalidOperationException";
        model.AddExceptionTypeCommand.Execute(null);
        Assert.True(model.BreakOnThrown);
        Assert.Equal(WpfStudio.Contracts.Debugging.ThrownExceptionScope.OnlyListed, model.ThrownScope);
        await model.AttachCommand.ExecuteAsync(null);
    });

    private static void AssertSessionEnded(DebuggerViewModel model)
    {
        Assert.False(model.IsActive);
        Assert.False(model.IsStopped);
        Assert.Equal("Session ended", model.Status);
        Assert.Equal("", model.Error);
    }

    private static async Task Until(Func<bool> condition)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException("The debugger did not reach the expected state.");
            await Task.Delay(10);
        }
    }

    /// <param name="breakpoint">Shapes the one breakpoint before the session starts.</param>
    /// <param name="start">How the session starts, when not by attaching.</param>
    private Task WithAttachedModelAsync(string scenario, Func<DebuggerViewModel, Task> test, Action<BreakpointViewModel>? breakpoint = null, Func<DebuggerViewModel, Task>? start = null, BreakpointStore? store = null, DispatcherPriority posts = DispatcherPriority.Normal)
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    AdapterRun.UseScenario(scenario);
                    await using var model = new DebuggerViewModel(new DebugSession { AdapterPath = AdapterRun.LocateAdapter() }, new DispatcherPost(dispatcher, posts), new NoDebugAdapter(), _messenger, store ?? new BreakpointStore());
                    if (store is not null) await model.SetWorkspaceAsync(Workspace);
                    var item = new BreakpointViewModel { Path = Source, Line = 12 };
                    breakpoint?.Invoke(item);
                    model.Breakpoints.Add(item);
                    await model.AddWatchAsync("a");
                    model.AttachProcessId = Environment.ProcessId;
                    await (start is null ? model.AttachCommand.ExecuteAsync(null) : start(model));
                    await test(model);
                    result.TrySetResult();
                }
                catch (Exception exception) { result.TrySetException(exception); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true, Name = "Debugger flow test" };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        return result.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private sealed class DispatcherPost(Dispatcher dispatcher, DispatcherPriority priority = DispatcherPriority.Normal) : IUiDispatcher
    {
        public void Post(Action action) => dispatcher.BeginInvoke(action, priority);
        public Task InvokeAsync(Action action, CancellationToken cancellationToken = default) => dispatcher.InvokeAsync(action, DispatcherPriority.Normal, cancellationToken).Task;
    }
}
