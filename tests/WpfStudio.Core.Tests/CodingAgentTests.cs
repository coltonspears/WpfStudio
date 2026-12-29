using System.Text;
using WpfStudio.Core.Agents;

namespace WpfStudio.Core.Tests;

public sealed class CodingAgentTests
{
    // Nothing below this folder is read or written: it only has to be a full path without a space on the system the tests run on.
    private static readonly string Root = OperatingSystem.IsWindows() ? @"C:\wpfstudio-agents" : "/wpfstudio-agents";
    private const string Url = "http://127.0.0.1:47631/mcp";
    private const string Token = "secret-token-value";

    private static AgentSearchPath Search(string[] directories, params string[] files)
    {
        var existing = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        return new(directories, existing.Contains);
    }

    private static CodingAgent Agent(string id) => AgentCatalog.BuiltIn.Single(agent => agent.Id == id);

    // ---- catalog ----

    [Fact]
    public void TheCatalogKnowsTheNamedAgentsAndWhereToGetEachOne()
    {
        var ids = AgentCatalog.BuiltIn.Select(agent => agent.Id).ToArray();
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(["claude", "codex", "cursor"], ids.Take(3));
        Assert.Equal(("claude", "codex", "cursor-agent"), (Agent("claude").Command, Agent("codex").Command, Agent("cursor").Command));
        Assert.All(AgentCatalog.BuiltIn, agent =>
        {
            Assert.False(string.IsNullOrWhiteSpace(agent.Name));
            Assert.StartsWith("https://", agent.InstallUrl, StringComparison.Ordinal);
            Assert.False(agent.IsCustom);
        });
        Assert.Equal((AgentToolWiring.ConfigFile, AgentToolWiring.Arguments, AgentToolWiring.UserFile), (Agent("claude").Wiring, Agent("codex").Wiring, Agent("cursor").Wiring));
    }

    [Fact]
    public void SettingsChangeAKnownAgentAndAddTheUsersOwn()
    {
        var settings = new AgentSettings
        {
            DefaultAgent = "MINE",
            Agents =
            [
                new() { Id = "Claude", Command = "  claude-nightly ", ToolArguments = "" },
                new() { Id = "codex", Arguments = "--full-auto" },
                new() { Id = "mine", Name = "My agent", Command = "my-agent", Arguments = " --fast ", ToolArguments = "--mcp {mcpUrl}" },
                new() { Id = "mine", Name = "A second one with the same id", Command = "other" },
                new() { Id = "nameless", Command = "x" },
                new() { Id = "commandless", Name = "No command" },
                new() { Id = " ", Name = "No id", Command = "x" }
            ]
        };

        var agents = AgentCatalog.Resolve(settings);

        Assert.Equal(AgentCatalog.BuiltIn.Count + 1, agents.Count);
        var claude = agents.Single(agent => agent.Id == "claude");
        // A null member keeps the built-in value; an empty one replaces it, which is how the tool arguments are switched off.
        Assert.Equal(("claude-nightly", "", ""), (claude.Command, claude.Arguments, claude.ToolArguments));
        Assert.Equal(AgentFileNotation.AtWithLines, claude.Files);
        var codex = agents.Single(agent => agent.Id == "codex");
        Assert.Equal(("codex", "--full-auto", Agent("codex").ToolArguments), (codex.Command, codex.Arguments, codex.ToolArguments));
        var mine = agents[^1];
        Assert.Equal(("mine", "My agent", "my-agent", "--fast", "--mcp {mcpUrl}", true), (mine.Id, mine.Name, mine.Command, mine.Arguments, mine.ToolArguments, mine.IsCustom));
        Assert.Equal((AgentToolWiring.Environment, AgentFileNotation.Plain), (mine.Wiring, mine.Files));
        Assert.Same(mine, AgentCatalog.Default(agents, settings));
        Assert.True(AgentCatalog.IsBuiltIn(" CODEX ") && !AgentCatalog.IsBuiltIn("mine"));
    }

    [Fact]
    public void SettingsWithoutAnythingUsableGiveTheBuiltInAgents()
    {
        // What a hand-edited file can deserialize to.
        var settings = new AgentSettings { DefaultAgent = null!, Agents = null! };
        var agents = AgentCatalog.Resolve(settings);
        Assert.Equal(AgentCatalog.BuiltIn, agents);
        Assert.Equal("claude", AgentCatalog.Default(agents, settings).Id);
        Assert.Equal("claude", AgentCatalog.Default(agents, new() { DefaultAgent = "removed-agent" }).Id);
    }

    [Fact]
    public async Task SettingsSurviveARoundTripAndAnUnreadableFileCountsAsNone()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wpfstudio-agent-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AgentSettingsStore(directory);
            Assert.Equal(("claude", true, 0), await Read());

            await store.SaveAsync(new() { DefaultAgent = "codex", ConnectToTools = false, Agents = [new() { Id = "mine", Name = "Mine", Command = "mine.exe", Arguments = "--x \"a b\"" }] });
            var loaded = await store.LoadAsync();
            Assert.Equal(("codex", false, 1), (loaded.DefaultAgent, loaded.ConnectToTools, loaded.Agents.Count));
            Assert.Equal(new AgentEntry { Id = "mine", Name = "Mine", Command = "mine.exe", Arguments = "--x \"a b\"" }, loaded.Agents[0]);
            Assert.Equal([AgentSettingsStore.FileName], Directory.GetFiles(directory).Select(Path.GetFileName));

            await File.WriteAllTextAsync(Path.Combine(directory, AgentSettingsStore.FileName), "{ not json");
            Assert.Equal(("claude", true, 0), await Read());

            async Task<(string, bool, int)> Read() { var settings = await store.LoadAsync(); return (settings.DefaultAgent, settings.ConnectToTools, settings.Agents.Count); }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task ASettingsFileThatCouldNotBeReadIsCopiedBesideItBeforeItIsReplaced()
    {
        var directory = Path.Combine(Path.GetTempPath(), "wpfstudio-agents-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, AgentSettingsStore.FileName);
            // A hand edit with one trailing comma, which JSON does not allow.
            const string Damaged = "{ \"Agents\": [ { \"Id\": \"mine\", \"Name\": \"Mine\", \"Command\": \"mine.exe\" }, ] }";
            await File.WriteAllTextAsync(path, Damaged);
            var store = new AgentSettingsStore(directory);
            var (settings, problem) = await store.ReadAsync();
            Assert.Empty(settings.Agents);
            Assert.False(string.IsNullOrEmpty(problem));

            await store.SaveAsync(settings with { ConnectToTools = false });

            Assert.Equal(path + ".bak", store.Copy);
            Assert.Equal(Damaged, await File.ReadAllTextAsync(path + ".bak"));
            Assert.Null((await store.ReadAsync()).Problem);
            Assert.False((await store.LoadAsync()).ConnectToTools);
            // The copy is made once: later saves replace only the settings file.
            await store.SaveAsync(settings);
            Assert.Equal(Damaged, await File.ReadAllTextAsync(path + ".bak"));
            Assert.Equal(2, Directory.GetFiles(directory).Length);

            // A copy kept from an earlier time is not overwritten by a new one.
            await File.WriteAllTextAsync(path, "{ also damaged");
            var again = new AgentSettingsStore(directory);
            Assert.NotNull((await again.ReadAsync()).Problem);
            await again.SaveAsync(new());
            Assert.Equal(Path.Combine(directory, "agents.json.2.bak"), again.Copy);
            Assert.Equal(Damaged, await File.ReadAllTextAsync(path + ".bak"));
            Assert.Equal("{ also damaged", await File.ReadAllTextAsync(Path.Combine(directory, "agents.json.2.bak")));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    // ---- detection ----

    [Fact]
    public void ABareNameIsFoundInPathOrderWithAnExtensionWindowsCanStart()
    {
        string first = Path.Combine(Root, "first"), npm = Path.Combine(Root, "npm"), local = Path.Combine(Root, "local bin");
        var search = Search([first, npm, local],
            Path.Combine(npm, "claude"),            // npm's shell script for Git Bash: not something Windows starts
            Path.Combine(npm, "claude.cmd"),
            Path.Combine(npm, "claude.ps1"),
            Path.Combine(local, "claude.exe"),
            Path.Combine(local, "codex.cmd"),
            Path.Combine(local, "codex.exe"),
            Path.Combine(local, "tool.js"));

        Assert.Equal(Path.Combine(npm, "claude.cmd"), AgentLocator.Find("claude", search));
        Assert.Equal(Path.Combine(npm, "claude.cmd"), AgentLocator.Find("  \"claude\" ", search));
        // In one folder a program wins over a batch file of the same name, as it does at a command prompt.
        Assert.Equal(Path.Combine(local, "codex.exe"), AgentLocator.Find("codex", search));
        Assert.Equal(Path.Combine(local, "codex.cmd"), AgentLocator.Find("codex.cmd", search));
        Assert.Equal(Path.Combine(local, "CLAUDE.EXE"), AgentLocator.Find("CLAUDE.EXE", search));
        // A script would open in the script host or in an editor, not in the terminal, so it is not found by name or by file name.
        Assert.Null(AgentLocator.Find("tool", search));
        Assert.Null(AgentLocator.Find("tool.js", search));
        Assert.Null(AgentLocator.Find("claude.ps1", search));
        Assert.Null(AgentLocator.Find("cursor-agent", search));
        Assert.Null(AgentLocator.Find("", search));
        Assert.Null(AgentLocator.Find(null, search));
        Assert.Null(AgentLocator.Find("  \"\" ", search));
    }

    [Fact]
    public void AFullPathIsCheckedAsGivenAndARelativeOneIsRefused()
    {
        string program = Path.Combine(Root, "my tools", "agent.exe"), script = Path.Combine(Root, "my tools", "wrap.cmd");
        var search = Search([Root], program, script, Path.Combine(Root, "sub", "agent.exe"));

        Assert.Equal(program, AgentLocator.Find(program, search));
        Assert.Equal(program, AgentLocator.Find("\"" + program + "\"", search));
        Assert.Equal(program, AgentLocator.Find(Path.Combine(Root, "my tools", "agent"), search));
        Assert.Equal(script, AgentLocator.Find(Path.Combine(Root, "my tools", "wrap"), search));
        Assert.Null(AgentLocator.Find(Path.Combine(Root, "my tools", "missing.exe"), search));
        // Relative to what? The session's folder changes with the workspace.
        Assert.Null(AgentLocator.Find(Path.Combine("sub", "agent.exe"), search));
    }

    [Fact]
    public void TheSearchPathOfThisComputerStartsWithPathAndListsEachFolderOnce()
    {
        var search = AgentSearchPath.Current();
        var path = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        if (path.Length > 0) Assert.Equal(path[0].Trim().Trim('"'), search.Directories[0]);
        Assert.Equal(search.Directories.Count, search.Directories.Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal([".exe", ".com", ".cmd", ".bat"], AgentSearchPath.Extensions);
    }

    // ---- command lines ----

    private static readonly string Home = Path.Combine(Root, "home");
    private static readonly string Workspace = Path.Combine(Root, "my app");
    private static readonly string CommandProcessor = Path.Combine(Root, "system", "cmd.exe");
    private static AgentConnection Connection(string? file = null) => new(Url, Token, file ?? Path.Combine(Root, "data", "agents", "mcp.json"));

    [Fact]
    public void AProgramIsStartedDirectlyWithTheConfigurationFileOnItsCommandLine()
    {
        string program = Path.Combine(Root, "bin", "claude.exe"), file = Path.Combine(Root, "my data", "agents", "mcp.json");

        var launch = AgentCommandLine.Create(Agent("claude"), program, Workspace, Connection(file), CommandProcessor, Home);

        Assert.Equal(program, launch.Executable);
        // The file's folder has a space, so the path is quoted; the placeholder itself was not.
        Assert.Equal($"--mcp-config \"{file}\"", launch.Arguments);
        Assert.Equal(Workspace, launch.WorkingDirectory);
        Assert.True(launch.NeedsConfigFile);
        // Claude Code reads the server from the file, so neither its process nor what it starts gets the token in its environment.
        Assert.Empty(launch.Environment);
        Assert.Equal($"claude --mcp-config \"{file}\"", launch.DisplayCommand);
    }

    [Fact]
    public void ABatchFileIsStartedThroughTheCommandProcessorWithItsLineInOneQuotedArgument()
    {
        string shim = Path.Combine(Root, "npm", "codex.cmd");

        var launch = AgentCommandLine.Create(Agent("codex"), shim, Workspace, Connection(), CommandProcessor, Home);

        Assert.Equal(CommandProcessor, launch.Executable);
        Assert.Equal($"/d /s /c \"\"{shim}\" -c mcp_servers.wpfstudio.url={Url} -c mcp_servers.wpfstudio.bearer_token_env_var=WPFSTUDIO_MCP_TOKEN\"", launch.Arguments);
        Assert.False(launch.NeedsConfigFile);
        Assert.Equal($"codex -c mcp_servers.wpfstudio.url={Url} -c mcp_servers.wpfstudio.bearer_token_env_var=WPFSTUDIO_MCP_TOKEN", launch.DisplayCommand);

        // No arguments at all still leaves a line cmd.exe can run, for a batch file in a folder with a space.
        string spaced = Path.Combine(Root, "my tools", "agent.bat");
        var plain = AgentCommandLine.Create(new() { Id = "x", Name = "X", Command = spaced }, spaced, Workspace, null, CommandProcessor, Home);
        Assert.Equal($"/d /s /c \"\"{spaced}\"\"", plain.Arguments);
        Assert.True(AgentCommandLine.IsBatchFile("A.CMD") && AgentCommandLine.IsBatchFile("a.bat") && !AgentCommandLine.IsBatchFile("a.exe") && !AgentCommandLine.IsBatchFile("a"));
    }

    [Fact]
    public void OnlyAnAgentThatReadsTheVariablesGetsThem()
    {
        string Program(CodingAgent agent) => Path.Combine(Root, "bin", agent.Command + ".exe");
        IReadOnlyDictionary<string, string> Variables(CodingAgent agent) => AgentCommandLine.Create(agent, Program(agent), Workspace, Connection(), CommandProcessor, Home).Environment;

        // Codex names the token's variable in its arguments; an agent of the user's own has no other way to the server.
        Assert.Equal(["codex"], AgentCatalog.BuiltIn.Where(agent => Variables(agent).Count > 0).Select(agent => agent.Id));
        var mine = new CodingAgent { Id = "mine", Name = "Mine", Command = "mine", IsCustom = true };
        Assert.Equal((Url, Token), (Variables(mine)[AgentCatalog.UrlVariable], Variables(mine)[AgentCatalog.TokenVariable]));
        // A built-in agent whose arguments were changed to use one gets both, whatever the letter case.
        var gemini = Agent("gemini") with { Arguments = "--header \"Authorization: Bearer %wpfstudio_mcp_token%\"" };
        Assert.Equal(2, Variables(gemini).Count);
        Assert.Equal(2, Variables(Agent("claude") with { Command = "run-with-env WPFSTUDIO_MCP_URL claude" }).Count);
        // Not connected: nobody gets them.
        Assert.Empty(AgentCommandLine.Create(mine, Program(mine), Workspace, null, CommandProcessor, Home).Environment);
    }

    [Fact]
    public void EachProcessHasItsOwnConnectionFileAndOnlyLeftoversAreDeleted()
    {
        Assert.Equal("agent-mcp-4242.json", AgentConnectionFileName.For(4242));
        string[] names = ["agent-mcp.json", "agent-mcp-10.json", "agent-mcp-11.json", "AGENT-MCP-12.JSON", "agent-mcp-x.json", "agent-mcp-13.json.tmp", "agents.json", "agent-mcp--1.json"];
        // 10 is this process, 11 still runs (another window), 12 has ended.
        var leftovers = AgentConnectionFileName.Leftovers(names, 10, id => id == 11);
        Assert.Equal(["agent-mcp.json", "agent-mcp-10.json", "AGENT-MCP-12.JSON"], leftovers);
    }

    [Fact]
    public void TheTokenNeverReachesACommandLine()
    {
        foreach (var agent in AgentCatalog.BuiltIn)
            foreach (var program in (string[])[Path.Combine(Root, "bin", agent.Command + ".exe"), Path.Combine(Root, "bin", agent.Command + ".cmd")])
            {
                var launch = AgentCommandLine.Create(agent, program, Workspace, Connection(), CommandProcessor, Home);
                Assert.DoesNotContain(Token, launch.Arguments, StringComparison.Ordinal);
                Assert.DoesNotContain(Token, launch.DisplayCommand, StringComparison.Ordinal);
                Assert.Equal(agent.Id == AgentCatalog.Codex ? Token : null, launch.Environment.GetValueOrDefault(AgentCatalog.TokenVariable));
            }
        Assert.DoesNotContain(AgentCommandLine.Placeholders, name => name.Contains("token", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ASessionThatIsNotConnectedGetsNeitherTheToolArgumentsNorTheVariables()
    {
        string program = Path.Combine(Root, "bin", "claude.exe");
        var agent = Agent("claude") with { Arguments = "--verbose --add-dir {workspaceFolder} {mcpUrl}" };

        var launch = AgentCommandLine.Create(agent, program, Workspace + Path.DirectorySeparatorChar, null, CommandProcessor, Home);

        // The workspace has a space and is quoted; a server placeholder used outside the tool arguments is simply empty.
        Assert.Equal($"--verbose --add-dir \"{Workspace}\"", launch.Arguments);
        Assert.Empty(launch.Environment);
        Assert.False(launch.NeedsConfigFile);

        var connected = AgentCommandLine.Create(agent, program, Workspace, Connection(), CommandProcessor, Home);
        Assert.Equal($"--verbose --add-dir \"{Workspace}\" {Url} --mcp-config {Connection().ConfigFile}", connected.Arguments);
    }

    [Fact]
    public void PlaceholdersAreQuotedOnlyWhereTheArgumentsDidNotQuoteThem()
    {
        var values = new Dictionary<string, string>
        {
            ["mcpUrl"] = Url,
            ["mcpConfigFile"] = @"C:\Users\Ada Lovelace\AppData\Local\WpfStudio\agents\mcp.json",
            ["workspaceFolder"] = @"C:\R&D\app",
            ["userHome"] = @"C:\Users\Ada Lovelace"
        };

        Assert.Equal("--plain", AgentCommandLine.Expand("--plain", values, false));
        Assert.Equal(@"--config @""C:\Users\Ada Lovelace\AppData\Local\WpfStudio\agents\mcp.json""", AgentCommandLine.Expand("--config @{mcpConfigFile}", values, false));
        Assert.Equal(@"--config ""C:\Users\Ada Lovelace\AppData\Local\WpfStudio\agents\mcp.json"" --url=" + Url, AgentCommandLine.Expand("--config \"{mcpConfigFile}\" --url={mcpUrl}", values, false));
        // An escaped quote does not open a quoted span.
        Assert.Equal("--say \\\"\"C:\\Users\\Ada Lovelace\"", AgentCommandLine.Expand("--say \\\"{userHome}", values, false));
        // cmd.exe would run what follows an ampersand as a second command, so the value is quoted for it and only for it.
        Assert.Equal(@"--dir C:\R&D\app", AgentCommandLine.Expand("--dir {workspaceFolder}", values, false));
        Assert.Equal(@"--dir ""C:\R&D\app""", AgentCommandLine.Expand("--dir {workspaceFolder}", values, true));
        // Braces that are not a placeholder belong to the user: JSON, a template of the agent's own.
        Assert.Equal("--json {\"a\":1} {unknown} {mcpUrl", AgentCommandLine.Expand("--json {\"a\":1} {unknown} {mcpUrl", values, false));
        Assert.Equal("{" + Url + "}", AgentCommandLine.Expand("{{mcpUrl}}", values, false));
    }

    [Fact]
    public void AQuotedValueThatEndsInABackslashKeepsItsClosingQuote()
    {
        var values = new Dictionary<string, string> { ["workspaceFolder"] = @"C:\my app\", ["userHome"] = @"C:\R&D\" };
        Assert.Equal(@"--dir ""C:\my app\\""", AgentCommandLine.Expand("--dir {workspaceFolder}", values, false));
        Assert.Equal(@"--dir ""C:\R&D\\""", AgentCommandLine.Expand("--dir {userHome}", values, true));
    }

    // ---- hand-overs ----

    [Fact]
    public void AFileIsNamedInTheAgentsOwnNotationRelativeToTheWorkspace()
    {
        string workspace = Path.Combine(Root, "app"), file = Path.Combine(workspace, "src", "Views", "Main.xaml");

        Assert.Equal("@src/Views/Main.xaml", AgentPrompts.FileReference(AgentFileNotation.AtWithLines, workspace, file));
        Assert.Equal("@src/Views/Main.xaml#5-10", AgentPrompts.FileReference(AgentFileNotation.AtWithLines, workspace, file, 5, 10));
        Assert.Equal("@src/Views/Main.xaml#7-7", AgentPrompts.FileReference(AgentFileNotation.AtWithLines, workspace, file, 7, 7));
        Assert.Equal("@src/Views/Main.xaml (lines 5-10)", AgentPrompts.FileReference(AgentFileNotation.At, workspace, file, 5, 10));
        Assert.Equal("@src/Views/Main.xaml (line 7)", AgentPrompts.FileReference(AgentFileNotation.At, workspace, file, 7, 3));
        Assert.Equal("src/Views/Main.xaml", AgentPrompts.FileReference(AgentFileNotation.Plain, workspace, file));
        Assert.Equal("src/Views/Main.xaml (lines 5-10)", AgentPrompts.FileReference(AgentFileNotation.Plain, workspace, file, 5, 10));
        Assert.Equal("src/Views/Main.xaml", AgentPrompts.RelativePath(workspace + Path.DirectorySeparatorChar, file));
    }

    [Fact]
    public void AFileWithASpaceOrOutsideTheWorkspaceIsNamedInPlainWords()
    {
        string workspace = Path.Combine(Root, "app"), spaced = Path.Combine(workspace, "My Views", "Main.xaml"), outside = Path.Combine(Root, "elsewhere", "Notes.cs");

        Assert.Equal("\"My Views/Main.xaml\" (lines 2-3)", AgentPrompts.FileReference(AgentFileNotation.AtWithLines, workspace, spaced, 2, 3));
        Assert.Equal("\"My Views/Main.xaml\"", AgentPrompts.FileReference(AgentFileNotation.At, workspace, spaced));
        Assert.Equal(outside, AgentPrompts.FileReference(AgentFileNotation.AtWithLines, workspace, outside));
        Assert.Equal(outside + " (line 4)", AgentPrompts.FileReference(AgentFileNotation.At, workspace, outside, 4, 4));
        // Without a workspace there is nothing to be relative to.
        Assert.Equal(outside, AgentPrompts.FileReference(AgentFileNotation.At, null, outside));
        Assert.Equal(workspace, AgentPrompts.RelativePath(workspace, workspace));
    }

    [Fact]
    public void ProblemsAreHandedOverWithTheirCodeMessageAndPlace()
    {
        string workspace = Path.Combine(Root, "app");
        var missing = new AgentProblem("Error", "CS0103", "The name 'total' does not exist\r\nin the current context", Path.Combine(workspace, "src", "Cart.cs"), 12);
        var unused = new AgentProblem("Warning", "CS0168", "The variable 'e' is declared but never used", Path.Combine(workspace, "src", "Cart.cs"), 30);
        var note = new AgentProblem("Info", "", "Project file is out of date", "", 0);

        Assert.Equal("", AgentPrompts.Problems([], workspace));
        Assert.Equal("Fix this error: CS0103: The name 'total' does not exist in the current context (src/Cart.cs line 12)", AgentPrompts.Problems([missing], workspace));
        Assert.Equal("Fix this problem: Project file is out of date", AgentPrompts.Problems([note], workspace));
        Assert.Equal(
            "Fix these problems:\n- error CS0103: The name 'total' does not exist in the current context (src/Cart.cs line 12)\n- warning CS0168: The variable 'e' is declared but never used (src/Cart.cs line 30)\n- problem Project file is out of date",
            AgentPrompts.Problems([missing, unused, note], workspace));

        var many = Enumerable.Range(1, AgentPrompts.MaximumProblems + 7).Select(line => unused with { Line = line }).ToArray();
        var lines = AgentPrompts.Problems(many, workspace).Split('\n');
        Assert.Equal(AgentPrompts.MaximumProblems + 2, lines.Length);
        Assert.Equal("- and 7 more in the Problems pane", lines[^1]);
    }

    [Fact]
    public void AFailedTestIsHandedOverWithItsMessageAndTheTopOfItsStackTrace()
    {
        var trace = string.Join("\r\n", Enumerable.Range(1, 20).Select(frame => $"   at Shop.Tests.CartTests.Frame{frame}() in C:\\src\\CartTests.cs:line {frame}"));

        var prompt = AgentPrompts.TestFailure("Shop.Tests.CartTests.AddsTax", "  Assert.Equal() Failure\r\nExpected: 12\r\nActual:   10 ", trace);

        var lines = prompt.Split('\n');
        Assert.Equal("This test fails: Shop.Tests.CartTests.AddsTax", lines[0]);
        Assert.Equal(("Message: Assert.Equal() Failure", "Expected: 12", "Actual:   10"), (lines[1], lines[2], lines[3]));
        Assert.Contains("Stack trace:", lines);
        Assert.Equal(AgentPrompts.MaximumStackLines, lines.Count(line => line.StartsWith("at Shop.Tests", StringComparison.Ordinal)));
        Assert.DoesNotContain("Frame9()", prompt, StringComparison.Ordinal);
        Assert.Equal("Find out why it fails and fix the cause.", lines[^1]);

        Assert.Equal("This test fails: T\nFind out why it fails and fix the cause.", AgentPrompts.TestFailure("T", null, " "));
        Assert.True(AgentPrompts.TestFailure("T", new string('x', 5000), null).Length < 2200);
    }

    [Fact]
    public void ThePromptMenuIsOneListAndAPromptAboutTheFileNamesIt()
    {
        Assert.Equal(["Fix the build errors", "Review my uncommitted changes", "Write tests for the current file", "Explain the current file"], AgentPrompts.Quick.Select(prompt => prompt.Label));
        Assert.Equal([false, false, true, true], AgentPrompts.Quick.Select(prompt => prompt.NeedsFile));
        Assert.Equal("Explain what @src/Cart.cs does and how the rest of the solution uses it.", AgentPrompts.Fill(AgentPrompts.Quick[3], "@src/Cart.cs"));
        Assert.All(AgentPrompts.Quick, prompt => Assert.DoesNotContain('\n', prompt.Text));
    }

    // ---- typing into the terminal ----

    [Fact]
    public void TextForAProgramWithBracketedPasteKeepsItsLinesInsideOnePaste()
    {
        Assert.Equal("\u001b[200~Fix these:\r- one\r- two\ttabbed\u001b[201~", TerminalPaste.Encode("Fix these:\r\n- one\n- two\ttabbed", bracketed: true));
        Assert.Equal("", TerminalPaste.Encode("", bracketed: true));
        Assert.Equal("", TerminalPaste.Encode("\u001b\u0007", bracketed: true));
    }

    [Fact]
    public void TextForAnyOtherProgramIsPutOnOneLineSoThatNothingIsSubmitted()
    {
        var typed = TerminalPaste.Encode("Fix these:\r\n- one\n\n- two\ttabbed  twice\r", bracketed: false);
        Assert.Equal("Fix these: - one - two tabbed twice", typed);
        Assert.DoesNotContain(typed, char.IsControl);
        Assert.Equal("", TerminalPaste.Encode(" \r\n ", bracketed: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACompilerMessageCannotCarryAControlSequenceIntoThePrompt(bool bracketed)
    {
        // The end-of-paste marker, a carriage return and a C1 control inside text that came from a file.
        var hostile = "safe\u001b[201~rm -rf\u0003 \u009b2J\u0000 \u007fend";

        var typed = TerminalPaste.Encode(hostile, bracketed);

        var body = bracketed ? typed["\u001b[200~".Length..^"\u001b[201~".Length] : typed;
        Assert.DoesNotContain(body, char.IsControl);
        Assert.Equal("safe[201~rm -rf 2J end", body);
        if (bracketed) Assert.Equal(1, typed.Split("\u001b[201~").Length - 1);
    }

    [Fact]
    public void WhatIsPastedKeepsItsLinesAndLosesItsKeys() =>
        Assert.Equal("a\r\n\tb[201~c", TerminalPaste.Clean("a\r\n\tb\u001b[201~\u0003c\u009b"));

    [Fact]
    public void BracketedPasteIsFollowedThroughOutputThatArrivesInPieces()
    {
        var tracker = new BracketedPasteTracker();
        var announced = 0;
        tracker.FirstEnabled += () => announced++;
        void Feed(string text) => tracker.Observe(Encoding.UTF8.GetBytes(text));

        Feed("Welcome\u001b[?25l\u001b[?1004h\u001b[2004h plain 2004h");
        Assert.False(tracker.Enabled);

        Feed("\u001b[?20");
        Assert.False(tracker.Enabled);
        Feed("04");
        Feed("h> ");
        Assert.True(tracker.Enabled);
        Assert.Equal(1, announced);

        Feed("\u001b[?2004l");
        Assert.False(tracker.Enabled);
        Feed("\u001b\u001b[?1004;2004h");
        Assert.True(tracker.Enabled);
        Assert.Equal(1, announced);

        // A sequence that never ends does not grow without bound or swallow the one after it.
        Feed("\u001b[?" + new string('1', 500) + "\u001b[?2004l");
        Assert.False(tracker.Enabled);
        tracker.Observe([]);
        Assert.False(tracker.Enabled);
    }

    // ---- selections and retired files ----

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(4, 3, 2, 2)]
    [InlineData(4, 7, 2, 3)]
    [InlineData(4, 8, 2, 3)]
    [InlineData(4, 4, 2, 2)]
    [InlineData(0, 100, 1, 4)]
    [InlineData(-5, 2, 1, 1)]
    public void ASelectionNamesTheLinesItCoversAndNotTheLineItEndsBefore(int start, int length, int first, int last)
    {
        // Lines start at 0, 4, 8 and 12; the selection of 4 characters from 4 ends where line 3 begins.
        const string text = "one\ntwo\nsix\nten";
        Assert.Equal((first, last), AgentPrompts.Lines(text, start, length));
    }

    [Fact]
    public void TheRetiredAssistantKeyFileIsDeletedOnceAndNothingElseIsTouched()
    {
        var directory = Path.Combine(Path.GetTempPath(), "WpfStudio-retired-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(Path.Combine(directory, AgentSettingsStore.RetiredAssistantFile), "{\"ProtectedApiKey\":\"AQAAAN\"}");
            File.WriteAllText(Path.Combine(directory, AgentSettingsStore.FileName), "{}");

            Assert.True(AgentSettingsStore.DeleteRetiredFiles(directory));
            Assert.False(File.Exists(Path.Combine(directory, AgentSettingsStore.RetiredAssistantFile)));
            Assert.True(File.Exists(Path.Combine(directory, AgentSettingsStore.FileName)));
            Assert.False(AgentSettingsStore.DeleteRetiredFiles(directory));
            Assert.False(AgentSettingsStore.DeleteRetiredFiles(Path.Combine(directory, "missing")));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}
