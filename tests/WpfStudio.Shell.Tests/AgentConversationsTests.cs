using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.Extensions.DependencyInjection;
using WpfStudio.App.Features.Agents;
using WpfStudio.App.Features.Agents.Conversations;
using WpfStudio.App.Features.Agents.Conversations.Messages;
using WpfStudio.Contracts;
using WpfStudio.Core;
using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Resuming, restoring and sharing conversations in the Agents pane, with a fake program and conversations in the test's own folder.
/// </summary>
public sealed class AgentConversationsTests
{
    private const string LoginId = "11111111-1111-1111-1111-111111111111";
    private const string SearchId = "22222222-2222-2222-2222-222222222222";

    public AgentConversationsTests()
    {
        AgentSessionTabs.ConversationInterval = TimeSpan.FromMilliseconds(50);
    }

    [Fact]
    public Task ANewSessionTakesItsTitleFromTheConversationAndResumesItOnceItHasEnded() => RunAsync(async test =>
    {
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        var session = Assert.Single(test.Agents.Sessions);
        var id = Assert.IsType<string>(session.ConversationId);
        Assert.Equal("--session-id " + id, test.Starter.Started.Last().Launch.Arguments);
        Assert.False(session.HasConversation);

        test.AddConversation(id, test.Shop, "Fix the login");
        await UntilAsync(() => session.Title == "Fix the login");
        Assert.False(session.CanResume);

        test.Starter.Started.Last().Process.Exit(0);
        await UntilAsync(() => session.CanResume);
        await test.Agents.ResumeSessionCommand.ExecuteAsync(session);

        Assert.Same(session, Assert.Single(test.Agents.Sessions));
        Assert.Equal("--resume " + id, test.Starter.Started.Last().Launch.Arguments);
        Assert.True(session.IsRunning);
        Assert.Equal("Fix the login", session.Title);
    });

    [Fact]
    public Task ANewConversationInATabHasAnIdOfItsOwn() => RunAsync(async test =>
    {
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        var session = Assert.Single(test.Agents.Sessions);
        var id = Assert.IsType<string>(session.ConversationId);
        test.AddConversation(id, test.Shop, "Fix the login");
        await UntilAsync(() => session.HasConversation);

        await test.Agents.RestartCommand.ExecuteAsync(session);

        Assert.NotEqual(id, session.ConversationId);
        Assert.False(session.HasConversation);
        Assert.Equal("Claude Code", session.Title);
    });

    [Fact]
    public Task ATabTheUserNamedKeepsItsName() => RunAsync(async test =>
    {
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        var session = Assert.Single(test.Agents.Sessions);
        test.Context.Dialogs.Prompts.Enqueue(" Login ");
        await test.Agents.RenameSessionCommand.ExecuteAsync(session);

        test.AddConversation(Assert.IsType<string>(session.ConversationId), test.Shop, "Fix the login");
        await UntilAsync(() => session.HasConversation);

        Assert.Equal("Login", session.Title);
    });

    [Fact]
    public Task TheOpenTabsAreRememberedWithTheirSolution() => RunAsync(async test =>
    {
        test.OpenSolution(test.Shop);
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        var id = Assert.IsType<string>(Assert.Single(test.Agents.Sessions).ConversationId);
        test.AddConversation(id, test.Shop, "Fix the login");

        await UntilAsync(async () => (await test.Remembered.LoadAsync(test.Shop)).Any(tab => tab.Title == "Fix the login"));

        var tab = Assert.Single(await test.Remembered.LoadAsync(test.Shop));
        Assert.Equal((AgentCatalog.ClaudeCode, id, test.Shop), (tab.AgentId, tab.ConversationId, tab.Folder));

        await test.Agents.CloseCommand.ExecuteAsync(null);
        await UntilAsync(async () => (await test.Remembered.LoadAsync(test.Shop)).Count == 0);
    });

    [Fact]
    public Task OpeningASolutionBringsItsTabsBackWithoutStartingThem() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        await test.Remembered.SaveAsync(test.Shop,
        [
            test.Tab(LoginId, "Fix the login"),
            test.Tab(SearchId, "Its conversation was deleted")
        ]);

        test.OpenSolution(test.Shop);
        await UntilAsync(() => test.Agents.HasSessions);

        var session = Assert.Single(test.Agents.Sessions);
        Assert.True(session.IsRestored);
        Assert.True(session.CanResume);
        Assert.Same(session, test.Agents.SelectedSession);
        Assert.Empty(test.Starter.Started);
        Assert.True(await test.Agents.ConfirmEndSessionsAsync(null));

        await test.Agents.ResumeSessionCommand.ExecuteAsync(session);

        Assert.True(session.IsRunning);
        Assert.Equal((test.Shop, "--resume " + LoginId), (test.Starter.Started.Single().Launch.WorkingDirectory, test.Starter.Started.Single().Launch.Arguments));
    });

    [Fact]
    public Task ARestoredTabFindsAConversationWhoseIdWasNotKnown() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        await test.Remembered.SaveAsync(test.Shop, [test.Tab(null, "Claude Code")]);

        test.OpenSolution(test.Shop);
        await UntilAsync(() => test.Agents.HasSessions);

        Assert.Equal((LoginId, "Fix the login"), (Assert.Single(test.Agents.Sessions).ConversationId, test.Agents.Sessions.Single().Title));
    });

    [Fact]
    public Task RestoredTabsLeaveWithTheirSolutionAndComeBackWithIt() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        await test.Remembered.SaveAsync(test.Shop, [test.Tab(LoginId, "Fix the login")]);
        test.OpenSolution(test.Shop);
        await UntilAsync(() => test.Agents.HasSessions);

        test.OpenSolution(null);
        Assert.False(test.Agents.HasSessions);
        Assert.Null(test.Agents.SelectedSession);

        test.OpenSolution(test.Shop);
        await UntilAsync(() => test.Agents.HasSessions);
        Assert.Single(await test.Remembered.LoadAsync(test.Shop));
    });

    [Fact]
    public Task ATabThatWasNotResumedStaysRememberedWhenAnotherOneOfItsSolutionIsClosedLater() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        await test.Remembered.SaveAsync(test.Shop, [test.Tab(LoginId, "Fix the login")]);
        test.OpenSolution(test.Shop);
        await UntilAsync(() => test.Agents.HasSessions);
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        var started = Assert.IsType<AgentSessionViewModel>(test.Agents.SelectedSession);
        test.AddConversation(Assert.IsType<string>(started.ConversationId), test.Shop, "Speed up the search");
        await UntilAsync(async () => (await test.Remembered.LoadAsync(test.Shop)).Any(tab => tab.Title == "Speed up the search"));

        test.OpenSolution(null);
        Assert.Same(started, Assert.Single(test.Agents.Sessions));
        await test.Agents.CloseCommand.ExecuteAsync(started);

        await UntilAsync(async () => (await test.Remembered.LoadAsync(test.Shop)).All(tab => tab.Title != "Speed up the search"));
        Assert.Equal(LoginId, Assert.Single(await test.Remembered.LoadAsync(test.Shop)).ConversationId);
    });

    [Fact]
    public Task ATabWhoseConversationCannotBeReadStaysRemembered() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        var unreadable = test.AddConversation(SearchId, test.Shop, "Speed up the search");
        await test.Remembered.SaveAsync(test.Shop, [test.Tab(LoginId, "Fix the login"), test.Tab(SearchId, "Speed up the search")]);

        await using (File.Open(unreadable, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            test.OpenSolution(test.Shop);
            await UntilAsync(() => test.Agents.HasSessions);
            test.Context.Dialogs.Prompts.Enqueue("Login");
            await test.Agents.RenameSessionCommand.ExecuteAsync(Assert.Single(test.Agents.Sessions));
            await UntilAsync(async () => (await test.Remembered.LoadAsync(test.Shop)).Any(tab => tab.Title == "Login"));
        }

        Assert.Contains(await test.Remembered.LoadAsync(test.Shop), tab => tab.ConversationId == SearchId);

        test.OpenSolution(null);
        test.OpenSolution(test.Shop);
        await UntilAsync(() => test.Agents.Sessions.Count == 2);
    });

    [Fact]
    public Task AConversationThatCouldBelongToTwoSessionsIsLeftToNeither() => RunAsync(async test =>
    {
        await test.UseFakeProgramAsync(AgentCatalog.Codex);
        test.Agents.DefaultAgent = test.Agents.Agents.Single(agent => agent.Id == AgentCatalog.Codex);
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        await test.Agents.NewSessionCommand.ExecuteAsync(null);

        test.AddCodexConversation(LoginId, test.Shop, "Fix the login");
        await Task.Delay(AgentSessionTabs.ConversationInterval * 10);

        Assert.All(test.Agents.Sessions, session => Assert.False(session.HasConversation));
    });

    [Fact]
    public Task ASessionFindsTheConversationItsAgentNamed() => RunAsync(async test =>
    {
        await test.UseFakeProgramAsync(AgentCatalog.Codex);
        test.Agents.DefaultAgent = test.Agents.Agents.Single(agent => agent.Id == AgentCatalog.Codex);
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        var session = Assert.Single(test.Agents.Sessions);
        Assert.Null(session.ConversationId);

        test.AddCodexConversation(LoginId, test.Shop, "Fix the login");
        await UntilAsync(() => session.HasConversation);

        Assert.Equal((LoginId, "Fix the login"), (session.ConversationId, session.Title));
    });

    [Fact]
    public Task ResumingAConversationThatIsOpenShowsItsTab() => RunAsync(async test =>
    {
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        var first = test.Agents.Sessions.Single();
        test.AddConversation(Assert.IsType<string>(first.ConversationId), test.Shop, "Fix the login");
        await UntilAsync(() => first.HasConversation);
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        test.Agents.IsHistoryShown = true;

        test.Context.Shell.Messenger.Send(new ResumeConversationMessage(Assert.IsType<WpfStudio.Core.Agents.History.AgentConversation>(first.Conversation)));

        Assert.Same(first, test.Agents.SelectedSession);
        Assert.Equal(2, test.Starter.Started.Count);
        Assert.False(test.Agents.IsHistoryShown);
    });

    [Fact]
    public Task AConversationCanBeResumedFromTheHistory() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        await test.History.RefreshCommand.ExecuteAsync(null);
        test.Agents.IsHistoryShown = true;

        var conversation = Assert.Single(test.History.Conversations);
        Assert.True(conversation.CanResume);
        test.History.OpenCommand.Execute(conversation);
        await UntilAsync(() => test.Starter.Started.Count == 1);

        Assert.Equal("--resume " + LoginId, test.Starter.Started.Single().Launch.Arguments);
        Assert.Equal("Fix the login", Assert.Single(test.Agents.Sessions).Title);
        Assert.True(test.Agents.IsSessionShown);
    });

    [Fact]
    public Task AnotherAgentGoesOnFromAConversationWithItsTranscript() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        await test.UseFakeProgramAsync(AgentCatalog.Codex);
        await test.History.RefreshCommand.ExecuteAsync(null);

        var codex = Assert.Single(test.History.Conversations).Continuations.Single(agent => agent.Name == "Codex");
        codex.ContinueCommand.Execute(null);
        await UntilAsync(() => test.Starter.Started is [{ Process.Typed.Count: 1 }]);

        Assert.Equal(AgentCatalog.Codex, Assert.Single(test.Agents.Sessions).Agent.Id);
        var typed = test.Starter.Started.Single().Process.Typed.Single();
        Assert.Contains("my conversation with Claude Code about \"Fix the login\"", typed, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', typed);
        var path = typed.Split('"')[1];
        Assert.StartsWith(Path.Combine(test.Context.Root, "state"), path, StringComparison.Ordinal);
        var transcript = await File.ReadAllTextAsync(path);
        Assert.Contains("Fix the login", transcript, StringComparison.Ordinal);
        Assert.Contains("Done.", transcript, StringComparison.Ordinal);
    });

    [Fact]
    public Task ASavedConversationCanBeContinuedByTheDefaultAgent() => RunAsync(async test =>
    {
        var path = await test.Context.CreateFileAsync("from-a-colleague.md", "# Fix the login");
        test.Context.Dialogs.OpenPaths.Enqueue(path);

        await test.History.ContinueFileCommand.ExecuteAsync(null);
        await UntilAsync(() => test.Starter.Started is [{ Process.Typed.Count: 1 }]);

        Assert.Contains("\"" + path + "\"", test.Starter.Started.Single().Process.Typed.Single(), StringComparison.Ordinal);
    });

    [Fact]
    public Task AConversationCanBeSavedAndCopiedAsMarkdown() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        await test.History.RefreshCommand.ExecuteAsync(null);
        var conversation = Assert.Single(test.History.Conversations);
        var path = Path.Combine(test.Context.Root, "saved.md");
        test.Context.Dialogs.SavePaths.Enqueue(path);

        conversation.SaveCommand.Execute(null);
        await UntilAsync(() => test.History.Status == "Saved as " + path + ".");
        conversation.CopyCommand.Execute(null);
        await UntilAsync(() => test.History.Status == "Copied as Markdown.");

        Assert.Equal(await File.ReadAllTextAsync(path), test.Context.Desktop.Copied.Last());
    });

    [Fact]
    public Task ReadingAConversationOpensItInAnEditor() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        await test.History.RefreshCommand.ExecuteAsync(null);

        Assert.Single(test.History.Conversations).ReadCommand.Execute(null);
        await UntilAsync(() => test.Host.Opened.Count == 1);

        Assert.Equal("Fix the login.md", Path.GetFileName(test.Host.Opened.Single()));
    });

    [Fact]
    public Task ReadingATabOpensItsConversationInAnEditor() => RunAsync(async test =>
    {
        await test.Agents.NewSessionCommand.ExecuteAsync(null);
        var session = Assert.Single(test.Agents.Sessions);
        test.AddConversation(Assert.IsType<string>(session.ConversationId), test.Shop, "Fix the login");
        await UntilAsync(() => session.CanRead);

        await test.Agents.ReadSessionCommand.ExecuteAsync(session);

        Assert.Equal("Fix the login.md", Path.GetFileName(Assert.Single(test.Host.Opened)));
    });

    [Fact]
    public Task TheHistoryStaysInTheSolutionUnlessAskedForMore() => RunAsync(async test =>
    {
        var other = Directory.CreateDirectory(Path.Combine(test.Context.Root, "Other")).FullName;
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        test.AddConversation(SearchId, other, "Speed up the search");
        await test.History.RefreshCommand.ExecuteAsync(null);
        Assert.Equal(["Fix the login"], Titles(test.History));

        test.History.IsEverywhere = true;
        await UntilAsync(() => test.History.Conversations.Count == 2);
        test.History.SearchText = "other search";
        Assert.Equal(["Speed up the search"], Titles(test.History));

        test.History.SearchText = "nothing like it";
        Assert.Empty(test.History.Conversations);
        Assert.Equal("No conversation matches the search.", test.History.EmptyText);
    });

    [Fact]
    public Task AConversationWhoseFolderIsGoneCanOnlyBeContinued() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, Path.Combine(test.Shop, "deleted"), "Fix the login");
        await test.History.RefreshCommand.ExecuteAsync(null);

        var conversation = Assert.Single(test.History.Conversations);

        Assert.False(conversation.CanResume);
        Assert.True(conversation.CanContinue);
    });

    [Fact]
    public Task TheHistoryOffersAnAgentThatIsFoundLater() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        var claude = test.Agents.Agents.Single(agent => agent.Id == AgentCatalog.ClaudeCode);
        claude.Command = Path.Combine(test.Context.Root, "missing", "claude.exe");
        await UntilAsync(() => claude is { IsDetected: true, IsInstalled: false });
        await test.History.RefreshCommand.ExecuteAsync(null);
        Assert.False(Assert.Single(test.History.Conversations).CanResume);

        await test.UseFakeProgramAsync(AgentCatalog.ClaudeCode);

        await UntilAsync(() => test.History.Conversations.Single().CanResume);
        Assert.True(test.History.Recent.Single().CanResume);
    });

    [Fact]
    public Task ANewerListingTakesOverFromOneThatIsStillRunning() => RunAsync(async test =>
    {
        var history = new SlowHistory();
        var sharing = test.Context.Services.GetRequiredService<IConversationSharing>();
        var conversations = new ConversationsViewModel(history, sharing, new WeakReferenceMessenger());
        conversations.Attach(test.Host, []);

        var first = conversations.RefreshCommand.ExecuteAsync(null);
        conversations.IsEverywhere = true;
        Assert.Equal(2, history.Lists.Count);

        history.Answer(1, "From every folder");
        await UntilAsync(() => conversations.Conversations.Count == 1);
        history.Answer(0, "From the solution");
        await first;

        Assert.Equal(["From every folder"], Titles(conversations));
    });

    [Fact]
    public Task AConversationIsWrittenIntoTheDataFolderWhateverItsIdIs() => RunAsync(async test =>
    {
        test.AddConversation(LoginId, test.Shop, "Fix the login");
        var found = await test.Context.Services.GetRequiredService<IAgentHistory>().ListAsync(null);
        var sharing = test.Context.Services.GetRequiredService<IConversationSharing>();
        var folder = Path.Combine(test.Context.Root, "state", "agent-conversations") + Path.DirectorySeparatorChar;

        foreach (var id in new[] { @"..\..\outside", "../../outside", "..", Path.Combine(test.Context.Root, "outside") })
        {
            var path = await sharing.WriteAsync(Assert.Single(found.Conversations) with { Id = id });

            Assert.StartsWith(folder, Path.GetFullPath(path), StringComparison.Ordinal);
            Assert.True(File.Exists(path));
        }
    });

    private static List<string> Titles(ConversationsViewModel history) => [.. history.Conversations.Select(conversation => conversation.Title)];

    private static Task RunAsync(Func<Pane, Task> test)
    {
        var starter = new CodingAgentsViewModelTests.FakeAgentStarter();

        return ShellTestContext.OnUiThreadAsync(async context =>
        {
            context.Shell.Network.PassProxyToTerminals = false;
            var pane = new Pane(context, starter);
            await pane.Agents.InitializeAsync();
            pane.Agents.Attach(pane.Host);
            await pane.UseFakeProgramAsync(AgentCatalog.ClaudeCode);
            await test(pane);
        }, services => services.AddSingleton<IAgentProcessStarter>(starter));
    }

    /// <summary>
    /// The Agents pane with Claude Code as its default agent, in a solution called Shop.
    /// </summary>
    private sealed class Pane
    {
        public Pane(ShellTestContext context, CodingAgentsViewModelTests.FakeAgentStarter starter)
        {
            Context = context;
            Starter = starter;
            Shop = Directory.CreateDirectory(Path.Combine(context.Root, "Shop")).FullName;
            Host = new Host { AgentWorkspaceFolder = Shop };
            Remembered = new WorkspaceStateStore<SavedAgentSession>("agent-sessions", Path.Combine(context.Root, "state"));
        }

        public ShellTestContext Context { get; }

        public CodingAgentsViewModelTests.FakeAgentStarter Starter { get; }

        public string Shop { get; }

        public Host Host { get; }

        public WorkspaceStateStore<SavedAgentSession> Remembered { get; }

        public CodingAgentsViewModel Agents => Context.Shell.CodingAgents;

        public ConversationsViewModel History => Agents.Conversations;

        public void OpenSolution(string? folder)
        {
            Host.AgentWorkspaceFolder = folder;
            var workspace = folder is null ? null : new WorkspaceSnapshot(Path.Combine(folder, "App.sln"), "test", [], []);
            Context.Shell.Messenger.Send(new App.Services.WorkspaceChangedMessage(workspace));
        }

        public SavedAgentSession Tab(string? conversationId, string title) => new()
        {
            Id = Guid.NewGuid(),
            AgentId = AgentCatalog.ClaudeCode,
            ConversationId = conversationId,
            Title = title,
            Folder = Shop,
            Started = DateTimeOffset.Now.AddMinutes(-1)
        };

        public async Task UseFakeProgramAsync(string agent)
        {
            var program = await Context.CreateFileAsync(Path.Combine("bin", agent + ".exe"), "");
            foreach (var other in Agents.Agents.Where(item => !item.Command.StartsWith(Context.Root, StringComparison.Ordinal)))
            {
                other.Command = Path.Combine(Context.Root, "missing", other.Id + ".exe");
            }

            var item = Agents.Agents.Single(item => item.Id == agent);
            item.Command = program;
            await UntilAsync(() => item.IsInstalled && Agents.Agents.Count(other => other.IsInstalled) == Agents.Agents.Count(other => File.Exists(other.Command)));
        }

        public string AddConversation(string id, string folder, string prompt)
        {
            var project = string.Concat(folder.Select(letter => char.IsAsciiLetterOrDigit(letter) ? letter : '-'));
            var path = Path.Combine(Context.Root, "home", ".claude", "projects", project, id + ".jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "");
            File.WriteAllLines(path,
            [
                JsonSerializer.Serialize(new { type = "user", message = new { content = prompt }, cwd = folder, timestamp = DateTimeOffset.Now }),
                JsonSerializer.Serialize(new { type = "assistant", message = new { content = "Done." }, cwd = folder, timestamp = DateTimeOffset.Now })
            ]);

            return path;
        }

        public void AddCodexConversation(string id, string folder, string prompt)
        {
            var path = Path.Combine(Context.Root, "home", ".codex", "sessions", "2026", "12", "30", "rollout-2026-12-30T10-00-00-" + id + ".jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? "");
            File.WriteAllLines(path,
            [
                JsonSerializer.Serialize(new { type = "session_meta", payload = new { id, cwd = folder, source = "cli", timestamp = DateTimeOffset.Now } }),
                JsonSerializer.Serialize(new { type = "response_item", payload = new { type = "message", role = "user", content = new[] { new { type = "input_text", text = prompt } } } })
            ]);
        }
    }

    /// <summary>
    /// A history that answers when the test says so.
    /// </summary>
    private sealed class SlowHistory : IAgentHistory
    {
        public List<TaskCompletionSource<AgentHistoryList>> Lists { get; } = [];

        public Task<AgentHistoryList> ListAsync(AgentFolderScope? scope, CancellationToken cancellationToken = default)
        {
            var list = new TaskCompletionSource<AgentHistoryList>();
            Lists.Add(list);

            return list.Task;
        }

        public Task<IReadOnlyList<AgentMessage>> ReadAsync(AgentConversation conversation, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<AgentConversationMatch> FindAsync(AgentConversationClue clue, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public void Answer(int index, string title) => Lists[index].SetResult(new AgentHistoryList(
            [
                new AgentConversation
                {
                    AgentId = AgentCatalog.ClaudeCode,
                    Id = title,
                    Title = title,
                    Source = ""
                }
            ], []));
    }

    private sealed class Host : ICodingAgentHost
    {
        public string? AgentWorkspaceFolder { get; set; }

        public AgentFileContext? AgentFile => null;

        public List<string> Opened { get; } = [];

        public Task<int> SaveForAgentAsync() => Task.FromResult(0);

        public void ShowAgents()
        {
        }

        public void OpenAgentSettings()
        {
        }

        public Task OpenFileAsync(string path)
        {
            Opened.Add(path);

            return Task.CompletedTask;
        }
    }
}
