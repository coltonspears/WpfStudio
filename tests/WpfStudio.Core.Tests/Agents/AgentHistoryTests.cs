using WpfStudio.Core.Agents;
using WpfStudio.Core.Agents.History;

namespace WpfStudio.Core.Tests.Agents;

public sealed class AgentHistoryTests
{
    private const string FirstId = "11111111-1111-1111-1111-111111111111";
    private const string SecondId = "22222222-2222-2222-2222-222222222222";

    [Fact]
    public async Task ListAsyncReadsAClaudeConversation()
    {
        using var home = new AgentHome();
        home.AddClaude(FirstId, home.Shop,
            ClaudeUser(home.Shop, "Fix the login", "2026-12-28T10:00:00Z"),
            ClaudeAgent(home.Shop, "Done.", "2026-12-28T10:05:00Z"),
            new { type = "ai-title", aiTitle = "Repair the login form", sessionId = FirstId });

        var conversation = Assert.Single(await ListAsync(home));

        Assert.Equal(AgentCatalog.ClaudeCode, conversation.AgentId);
        Assert.Equal(FirstId, conversation.Id);
        Assert.Equal("Repair the login form", conversation.Title);
        Assert.Equal(home.Shop, conversation.Folder);
        Assert.Equal("main", conversation.Branch);
        Assert.Equal(DateTimeOffset.Parse("2026-12-28T10:00:00Z", null), conversation.Created);
        Assert.Equal(DateTimeOffset.Parse("2026-12-28T10:05:00Z", null), conversation.Updated);
    }

    [Theory]
    [InlineData("Fix the login\nIt fails.", "Fix the login")]
    [InlineData("<system-reminder>Be brief</system-reminder>\nFix the login", "Fix the login")]
    [InlineData("<Grid Margin=\"4\"/> why is this empty?", "<Grid Margin=\"4\"/> why is this empty?")]
    public async Task ListAsyncNamesAConversationAfterWhatTheUserTyped(string prompt, string title)
    {
        using var home = new AgentHome();
        home.AddClaude(FirstId, home.Shop, ClaudeUser(home.Shop, prompt, "2026-12-28T10:00:00Z"));

        Assert.Equal(title, Assert.Single(await ListAsync(home)).Title);
    }

    [Fact]
    public async Task ListAsyncPrefersTheTitleTheUserGave()
    {
        using var home = new AgentHome();
        home.AddClaude(FirstId, home.Shop,
            new { type = "custom-title", customTitle = "Login", sessionId = FirstId },
            ClaudeUser(home.Shop, "Fix the login", "2026-12-28T10:00:00Z"),
            new { type = "ai-title", aiTitle = "Repair the login form", sessionId = FirstId });

        Assert.Equal("Login", Assert.Single(await ListAsync(home)).Title);
    }

    [Fact]
    public async Task ListAsyncLeavesOutAConversationWithoutAPrompt()
    {
        using var home = new AgentHome();
        home.AddClaude(FirstId, home.Shop, "not json", new { type = "mode", mode = "normal" });

        Assert.Empty(await ListAsync(home));
    }

    [Fact]
    public async Task ListAsyncShowsAChangeToAFileItHasReadBefore()
    {
        using var home = new AgentHome();
        var path = home.AddClaude(FirstId, home.Shop, ClaudeUser(home.Shop, "Fix the login", "2026-12-28T10:00:00Z"));
        await ListAsync(home);

        await File.AppendAllTextAsync(path, "{\"type\":\"custom-title\",\"customTitle\":\"Login\"}\n");

        Assert.Equal("Login", Assert.Single(await ListAsync(home)).Title);
    }

    [Fact]
    public async Task ListAsyncReadsTheNamesAtBothEndsOfALongFile()
    {
        using var home = new AgentHome();
        var output = Enumerable.Repeat<object>(new { type = "progress", text = new string('x', 1000) }, 400);
        home.AddClaude(FirstId, home.Shop,
            [ClaudeUser(home.Shop, "Fix the login", "2026-12-28T10:00:00Z"), .. output, new { type = "ai-title", aiTitle = "Repair the login form" }]);

        var conversation = Assert.Single(await ListAsync(home));

        Assert.Equal("Repair the login form", conversation.Title);
        Assert.Equal(home.Shop, conversation.Folder);
    }

    [Fact]
    public async Task ListAsyncInScopeFindsTheWholeRepositoryAndNothingElse()
    {
        using var home = new AgentHome();
        var solution = Path.Combine(home.Shop, "src");
        var neighbour = home.Shop + "-old";
        home.AddClaude(FirstId, home.Shop, ClaudeUser(home.Shop, "In the root", "2026-12-28T10:00:00Z"));
        home.AddClaude(SecondId, solution, ClaudeUser(solution, "Beside the solution", "2026-12-28T11:00:00Z"));
        home.AddClaude("33333333", neighbour, ClaudeUser(neighbour, "Next door", "2026-12-28T12:00:00Z"));

        var list = await home.History.ListAsync(AgentFolderScope.Around(solution));

        Assert.Equal(["Beside the solution", "In the root"], list.Conversations.Select(conversation => conversation.Title));
    }

    [Fact]
    public async Task ReadAsyncLeavesOutWhatNobodyWrote()
    {
        using var home = new AgentHome();
        home.AddClaude(FirstId, home.Shop,
            new { type = "user", isMeta = true, message = new { role = "user", content = "Caveat" } },
            ClaudeUser(home.Shop, "Fix the login", "2026-12-28T10:00:00Z"),
            new { type = "assistant", message = new { role = "assistant", content = new object[] { new { type = "text", text = "I'll look." }, new { type = "tool_use", name = "Read" } } } },
            new { type = "user", message = new { role = "user", content = new object[] { new { type = "tool_result", content = "file text" } } } },
            new { type = "assistant", isSidechain = true, message = new { role = "assistant", content = "From a helper" } },
            ClaudeAgent(home.Shop, "Done.", "2026-12-28T10:05:00Z"));

        var messages = await home.History.ReadAsync(Assert.Single(await ListAsync(home)));

        Assert.Equal(
        [
            new AgentMessage(AgentSpeaker.User, "Fix the login"),
            new AgentMessage(AgentSpeaker.Agent, "I'll look.\n\nDone.")
        ], messages);
    }

    [Fact]
    public async Task ListAsyncReadsCodexsDatabase()
    {
        using var home = new AgentHome();
        var file = home.AddCodexFile(FirstId, CodexMessage("user", "input_text", "Fix the login"));
        AddCodexDatabase(home, 5, $"""
            INSERT INTO threads VALUES ('{FirstId}', '{file}', 1798452000, 1798455600, 'cli', '\\?\{home.Shop}', 'Fix the login', 0, 'main');
            INSERT INTO threads VALUES ('{SecondId}', '{file}2', 1798452000, 1798459200, 'vscode', '{home.Shop}', 'Compressed since', 0, NULL);
            INSERT INTO threads VALUES ('helper', 'x', 1, 1, '{"{"}"subagent":"review"{"}"}', '{home.Shop}', 'A helper', 0, NULL);
            INSERT INTO threads VALUES ('archived', 'x', 1, 1, 'cli', '{home.Shop}', 'Archived', 1, NULL);
            """);
        AddCodexDatabase(home, 4, $"INSERT INTO threads VALUES ('old', 'x', 1, 1, 'cli', '{home.Shop}', 'From an older version', 0, NULL);");

        var conversations = await ListAsync(home);

        Assert.Equal(["Compressed since", "Fix the login"], conversations.Select(conversation => conversation.Title));
        Assert.Equal([false, true], conversations.Select(conversation => conversation.CanRead));
        Assert.All(conversations, conversation => Assert.Equal(home.Shop, conversation.Folder));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798455600), conversations.Last().Updated);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("CREATE TABLE threads (id TEXT);")]
    public async Task ListAsyncReadsCodexsFilesWithoutADatabaseItKnows(string? database)
    {
        using var home = new AgentHome();
        if (database is not null)
        {
            SqliteFile.Create(Path.Combine(home.Path, ".codex", "state_9.sqlite"), database);
        }

        home.AddCodexFile(FirstId,
            CodexSession(FirstId, home.Shop, "cli"),
            CodexMessage("user", "input_text", "# AGENTS.md instructions for Shop"),
            CodexMessage("user", "input_text", "<environment_context>x</environment_context>"),
            CodexMessage("user", "input_text", "Fix the login"),
            CodexMessage("assistant", "output_text", "Done."));
        home.AddCodexFile(SecondId, CodexSession(SecondId, home.Shop, new { subagent = "review" }), CodexMessage("user", "input_text", "Review it"));

        var conversation = Assert.Single(await ListAsync(home));
        var messages = await home.History.ReadAsync(conversation);

        Assert.Equal((FirstId, "Fix the login", home.Shop, "main"), (conversation.Id, conversation.Title, conversation.Folder, conversation.Branch));
        Assert.Equal(["Fix the login", "Done."], messages.Select(message => message.Text));
    }

    [Fact]
    public async Task ListAsyncTellsCursorsTerminalConversationsFromThoseOfItsWindow()
    {
        using var home = new AgentHome();
        var project = CursorProject(home);
        home.AddCursorTranscript(FirstId, project, CursorMessage("user", "<timestamp>Monday</timestamp>\n<user_query>\nFix the login\n</user_query>"), CursorMessage("assistant", "Done."));
        home.AddCursorNote(FirstId, home.Shop);
        home.AddCursorTranscript(SecondId, project, CursorMessage("user", "<user_query>Explain the login</user_query>"));

        var list = await home.History.ListAsync(AgentFolderScope.Around(home.Shop));

        Assert.True(list.Conversations.Single(conversation => conversation.Title == "Fix the login").CanResume);
        Assert.False(list.Conversations.Single(conversation => conversation.Title == "Explain the login").CanResume);
        Assert.All(list.Conversations, conversation => Assert.Equal(home.Shop, conversation.Folder));
    }

    [Fact]
    public async Task ListAsyncReadsACopilotConversation()
    {
        using var home = new AgentHome();
        home.AddCopilot(FirstId,
            new { type = "session.start", timestamp = "2026-12-28T10:00:00Z", data = new { context = new { cwd = home.Shop, branch = "main" } } },
            new { type = "user.message", timestamp = "2026-12-28T10:00:01Z", data = new { content = "Fix the login" } },
            new { type = "assistant.message", timestamp = "2026-12-28T10:05:00Z", data = new { content = "Done." } });

        var conversation = Assert.Single(await ListAsync(home));
        var messages = await home.History.ReadAsync(conversation);

        Assert.Equal((FirstId, "Fix the login", home.Shop, "main"), (conversation.Id, conversation.Title, conversation.Folder, conversation.Branch));
        Assert.Equal(["Fix the login", "Done."], messages.Select(message => message.Text));
    }

    [Fact]
    public async Task ListAsyncReadsOpencodesDatabase()
    {
        using var home = new AgentHome();
        SqliteFile.Create(Path.Combine(home.Path, ".local", "share", "opencode", "opencode.db"), $$"""
            CREATE TABLE session (id, title, directory, parent_id, time_archived, time_created, time_updated);
            CREATE TABLE message (id, session_id, time_created, data);
            CREATE TABLE part (id, message_id, session_id, data);
            INSERT INTO session VALUES ('ses_1', 'Fix the login', '{{home.Shop}}', NULL, NULL, 1798452000000, 1798455600000);
            INSERT INTO session VALUES ('ses_2', 'A helper', '{{home.Shop}}', 'ses_1', NULL, 1, 1);
            INSERT INTO message VALUES ('m1', 'ses_1', 1, '{"role":"user"}'), ('m2', 'ses_1', 2, '{"role":"assistant"}'), ('m3', 'ses_2', 3, '{"role":"user"}');
            INSERT INTO part VALUES ('p1', 'm1', 'ses_1', '{"type":"text","text":"Fix it"}');
            INSERT INTO part VALUES ('p2', 'm1', 'ses_1', '{"type":"text","text":"added","synthetic":true}');
            INSERT INTO part VALUES ('p3', 'm2', 'ses_1', '{"type":"tool","tool":"read"}'), ('p4', 'm2', 'ses_1', '{"type":"text","text":"Done."}');
            INSERT INTO part VALUES ('p5', 'm3', 'ses_2', '{"type":"text","text":"Other"}');
            """);

        var conversation = Assert.Single(await ListAsync(home));
        var messages = await home.History.ReadAsync(conversation);

        Assert.Equal(("ses_1", "Fix the login", home.Shop), (conversation.Id, conversation.Title, conversation.Folder));
        Assert.Equal(["Fix it", "Done."], messages.Select(message => message.Text));
    }

    [Fact]
    public async Task ListAsyncReportsAnAgentItCannotReadAndListsTheOthers()
    {
        using var home = new AgentHome();
        home.AddClaude(FirstId, home.Shop, ClaudeUser(home.Shop, "Fix the login", "2026-12-28T10:00:00Z"));
        home.Write(Path.Combine(".local", "share", "opencode", "opencode.db"), "This is not a database, and it is long enough to be read as the header of one that is damaged.");

        var list = await home.History.ListAsync(null);

        Assert.Single(list.Conversations);
        Assert.StartsWith("The conversations of opencode could not be read: ", Assert.Single(list.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FindAsyncFindsTheConversationASessionBegan()
    {
        using var home = new AgentHome();
        home.AddClaude("before", home.Shop, ClaudeUser(home.Shop, "Earlier", "2026-12-28T09:00:00Z"));
        home.AddClaude("other", home.Shop, ClaudeUser(home.Shop, "Another tab's", "2026-12-28T10:00:10Z"));
        home.AddClaude("own", home.Shop, ClaudeUser(home.Shop, "This tab's", "2026-12-28T10:00:20Z"));
        home.AddClaude("below", Path.Combine(home.Shop, "src"), ClaudeUser(Path.Combine(home.Shop, "src"), "In another folder", "2026-12-28T10:00:15Z"));
        var clue = new AgentConversationClue(AgentCatalog.ClaudeCode, home.Shop, DateTimeOffset.Parse("2026-12-28T10:00:00Z", null))
        {
            Taken = ["other"]
        };

        Assert.Equal("own", (await home.History.FindAsync(clue)).Conversation?.Id);
        Assert.Equal("before", (await home.History.FindAsync(clue with { ConversationId = "before" })).Conversation?.Id);
        Assert.Equal(new AgentConversationMatch(null), await home.History.FindAsync(clue with { ConversationId = "gone" }));
        Assert.Equal(new AgentConversationMatch(null), await home.History.FindAsync(clue with { AgentId = "aider" }));
    }

    [Theory]
    [InlineData(AgentCatalog.ClaudeCode)]
    [InlineData(AgentCatalog.Codex)]
    [InlineData(AgentCatalog.Cursor)]
    [InlineData(AgentCatalog.Copilot)]
    public async Task FindAsyncFindsAKnownConversationThatIsTooOldToBeListed(string agent)
    {
        using var home = new AgentHome();
        File.SetLastWriteTimeUtc(AddConversation(home, agent, FirstId), DateTime.UtcNow.AddDays(-1));
        foreach (var number in Enumerable.Range(0, 300))
        {
            AddConversation(home, agent, "newer-" + number);
        }

        Assert.DoesNotContain(await ListAsync(home), conversation => conversation.Id == FirstId);

        var clue = new AgentConversationClue(agent, home.Shop, DateTimeOffset.Now)
        {
            ConversationId = FirstId
        };
        Assert.Equal(FirstId, (await home.History.FindAsync(clue)).Conversation?.Id);
    }

    [Theory]
    [InlineData(AgentCatalog.ClaudeCode)]
    [InlineData(AgentCatalog.Codex)]
    [InlineData(AgentCatalog.Cursor)]
    [InlineData(AgentCatalog.Copilot)]
    public async Task FindAsyncTellsAConversationItCannotReadFromOneThatIsGone(string agent)
    {
        using var home = new AgentHome();
        var path = AddConversation(home, agent, FirstId);
        var clue = new AgentConversationClue(agent, home.Shop, DateTimeOffset.Now)
        {
            ConversationId = FirstId
        };

        await using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var match = await home.History.FindAsync(clue);

            Assert.Null(match.Conversation);
            Assert.NotNull(match.Problem);
            Assert.Empty(await ListAsync(home));
        }

        Assert.Equal(FirstId, (await home.History.FindAsync(clue)).Conversation?.Id);
    }

    [Fact]
    public async Task FindAsyncDoesNotTakeACodexConversationForGoneWhileTheDatabaseCannotBeRead()
    {
        using var home = new AgentHome();
        SqliteFile.Create(Path.Combine(home.Path, ".codex", "state_9.sqlite"), "CREATE TABLE threads (id TEXT);");
        AddConversation(home, AgentCatalog.Codex, FirstId);
        var clue = new AgentConversationClue(AgentCatalog.Codex, home.Shop, DateTimeOffset.Now);

        Assert.Equal(FirstId, (await home.History.FindAsync(clue with { ConversationId = FirstId })).Conversation?.Id);
        Assert.NotNull((await home.History.FindAsync(clue with { ConversationId = SecondId })).Problem);
    }

    [Theory]
    [InlineData("2026-12-28T10:01:00Z", null, null)]
    [InlineData("2026-12-28T09:00:00Z", "2026-12-28T09:30:00Z", "own")]
    [InlineData("2026-12-28T10:30:00Z", null, "own")]
    public async Task FindAsyncLeavesAConversationThatAnotherSessionCanHaveBegun(string rivalBegan, string? rivalEnded, string? found)
    {
        using var home = new AgentHome();
        home.AddClaude("own", home.Shop, ClaudeUser(home.Shop, "Fix the login", "2026-12-28T10:02:00Z"));
        var rival = new AgentRun(DateTimeOffset.Parse(rivalBegan, null))
        {
            Ended = rivalEnded is null ? null : DateTimeOffset.Parse(rivalEnded, null)
        };
        var clue = new AgentConversationClue(AgentCatalog.ClaudeCode, home.Shop, DateTimeOffset.Parse("2026-12-28T10:00:00Z", null))
        {
            Rivals = [rival]
        };

        Assert.Equal(found, (await home.History.FindAsync(clue)).Conversation?.Id);
    }

    private static string AddConversation(AgentHome home, string agent, string id)
    {
        if (agent == AgentCatalog.Cursor)
        {
            home.AddCursorNote(id, home.Shop);
        }

        return agent switch
        {
            AgentCatalog.ClaudeCode => home.AddClaude(id, home.Shop, ClaudeUser(home.Shop, "Fix the login", "2026-12-28T10:00:00Z")),
            AgentCatalog.Codex      => home.AddCodexFile(id, CodexSession(id, home.Shop, "cli"), CodexMessage("user", "input_text", "Fix the login")),
            AgentCatalog.Cursor     => home.AddCursorTranscript(id, CursorProject(home), CursorMessage("user", "<user_query>Fix the login</user_query>")),
            _                       => home.AddCopilot(id,
                new { type = "session.start", timestamp = "2026-12-28T10:00:00Z", data = new { context = new { cwd = home.Shop, branch = "main" } } },
                new { type = "user.message", timestamp = "2026-12-28T10:00:01Z", data = new { content = "Fix the login" } })
        };
    }

    // Cursor names a project's folder after the letters and digits of its path.
    private static string CursorProject(AgentHome home) => string
        .Join('-', home.Shop.Split([':', '\\', '-', '.', '_', '~'], StringSplitOptions.RemoveEmptyEntries))
        .ToLowerInvariant();

    private static async Task<IReadOnlyList<AgentConversation>> ListAsync(AgentHome home)
    {
        var list = await home.History.ListAsync(null);
        Assert.Empty(list.Problems);

        return list.Conversations;
    }

    private static object ClaudeUser(string folder, string text, string time) =>
        new { type = "user", message = new { role = "user", content = text }, cwd = folder, gitBranch = "main", timestamp = time };

    private static object ClaudeAgent(string folder, string text, string time) =>
        new { type = "assistant", message = new { role = "assistant", content = new[] { new { type = "text", text } } }, cwd = folder, gitBranch = "main", timestamp = time };

    private static object CodexSession(string id, string folder, object source) =>
        new { type = "session_meta", timestamp = "2026-12-28T10:00:00Z", payload = new { id, cwd = folder, source, timestamp = "2026-12-28T10:00:00Z", git = new { branch = "main" } } };

    private static object CodexMessage(string role, string kind, string text) =>
        new { type = "response_item", timestamp = "2026-12-28T10:00:00Z", payload = new { type = "message", role, content = new[] { new { type = kind, text } } } };

    private static object CursorMessage(string role, string text) => new { role, message = new { content = new[] { new { type = "text", text } } } };

    private static void AddCodexDatabase(AgentHome home, int version, string rows) => SqliteFile.Create(
        Path.Combine(home.Path, ".codex", $"state_{version}.sqlite"),
        "CREATE TABLE threads (id, rollout_path, created_at, updated_at, source, cwd, title, archived, git_branch);" + rows);
}
