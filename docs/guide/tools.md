# Tools and profiling

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#tasks)

[Watch the full demo](walkthroughs/tools.mp4) · 11 minutes · All 10 topics in one narrated video

**In this chapter**

- [Set up a repeatable task](#set-up-a-repeatable-task)
- [Configure a coding agent](#configure-a-coding-agent)
- [Choose what an agent can do](#choose-what-an-agent-can-do)
- [Watch an agent use WpfStudio's tools](#watch-an-agent-use-wpfstudios-tools)
- [Check the IDE proxy](#check-the-ide-proxy)
- [Run only the selected SQL](#run-only-the-selected-sql)
- [Find what keeps an object alive](#find-what-keeps-an-object-alive)
- [Compare two heap snapshots](#compare-two-heap-snapshots)
- [Locate a slow operation](#locate-a-slow-operation)
- [Compare two performance traces](#compare-two-performance-traces)

## Set up a repeatable task

[Watch the clip](clips/tasks.mp4) · 29 seconds · Setup tour · Available in 0.1.19

Try a harmless process task such as `dotnet --version`. Keep a machine-specific path in a personal task. Review commands from shared files before running them.

1. Use Terminal for a one-off command and verify the working folder.
2. Choose New task to keep the command for later.
3. Name it and check the command and arguments before saving.

**Ctrl+Backtick** opens Terminal. Ctrl+C interrupts a process and Ctrl+Shift+F searches scrollback. For tasks with the same name, personal tasks override .wpfstudio/tasks.json, which overrides .vscode/tasks.json.

Use the active project and configuration variables for multi-project commands. The $msCompile problem matcher routes supported build messages to Problems. Check the working folder if a task runs against the wrong project.

## Configure a coding agent

[Watch the clip](clips/agents.mp4) · 76 seconds · Setup tour · Available in 0.1.19

Install and sign in to your chosen CLI first, and open the solution the agent should work in. This clip uses a harmless stand-in program in place of a real agent.

1. Choose Tools › Settings › Agents. Each agent shows its program, or how to install it.
2. Under Add your own agent, enter a name and the program that starts it, and choose Add.
3. Check its row: where the program was found, and the arguments each session gets.
4. Choose it as the Default agent: New session starts it.
5. Close Settings, open View › Agents, and choose New session.
6. Its tab shows the command line. Stop, restart or close each session on its own.
7. Choose Prompts and pick one: it is typed into the session, and you press Enter.

Sessions start in the solution's folder. Check the working folder, and review any file content or diagnostics before you send them to an agent.

If the command cannot start, verify the program path and sign-in in a terminal. In newer builds the page is Tools › Agents › Coding agents. Configure the MCP server separately if the agent needs IDE diagnostics or preview tools. See [agent setup](../mcp.md).

## Choose what an agent can do

[Watch the clip](clips/mcp.mp4) · 85 seconds · Setup tour · Additional options in 0.1.54

Use a trusted client and start with the minimum access your task requires. An agent can read unsaved work. Keep the token private, and turn the server off when you are done.

1. Choose Tools › Agents (MCP server). The server starts off, so nothing listens.
2. Turn on Run the MCP server. It listens on 127.0.0.1 only, at the address shown.
3. Keep the token private: it stays hidden here, and Copy puts it on the clipboard.
4. Read is always on. Control the IDE adds recordings, navigation and code changes.
5. Build and test, and Start programs, run your code: each is a separate choice.
6. Under Connect a client, pick your agent and copy its setup. The token stays hidden.
7. In the Agents pane, the dot turns green: new sessions get WpfStudio's tools.

In newer builds, open the server's page with Tools › Agents › MCP server; what an agent may do is on the Permissions page below it. Build and test and Start programs also require Control. When a tool is unavailable, check the client's address, its token and the permitted level. Build 0.1.54 exposes affected tests, type relationships, build timing and code metrics. See the [permission guide](../mcp.md).

## Watch an agent use WpfStudio's tools

[Watch the clip](clips/agent-tools.mp4) · 140 seconds · Walkthrough · Requires a newer build than 0.1.19

An agent connected to the MCP server works through the IDE. The language service finds and renames code for it, the Problems list tells it whether a change compiles, the Tests pane runs its tests, and the editor shows what it did. The clip uses a stand-in agent: a script that makes real calls to the server for one fixed task, one call each time you press Enter. A real agent chooses its own calls, and they show up in the same places.

1. Choose Tools › Agents (MCP server), and turn on Run the MCP server.
2. This task runs the tests: allow Build and test, and let agents save what they change.
3. Close Settings, and choose New session: the agent gets the server's address and token.
4. Give it the task. code_references finds every use of Count, in C# and in XAML.
5. code_rename without apply returns the plan: the files, and the edits in each.
6. With apply, the IDE's change review opens, and nothing changes until you accept.
7. problems_list: no errors. The language service checked the change, with no build.
8. tests_run runs them in the Tests pane, where you watch the same run.
9. debug_set_breakpoint sets a breakpoint in the code it changed, as you would.
10. studio_open_file brings a file and line in front of you: here, the new breakpoint.
11. Under Recent activity, Settings lists every call: the tool, the client and how long it took.
12. When the task is done, turn the server off.

In newer builds, these settings are under Tools › Agents, on the pages MCP server, Permissions and Activity. A tool whose level is off is not offered to the agent at all. A rename always waits for you in the change review, whatever the levels allow, and Undo last workspace edit takes all of it back. Without Agents may save open documents, a rename stays unsaved in the editor, and a test run is refused while a document has unsaved edits. An agent removes only the breakpoints it set, unless it passes `force`. See [every tool and the level it needs](../mcp.md#the-tools).

## Check the IDE proxy

[Watch the clip](clips/proxy.mp4) · 27 seconds · Setup tour · Additional options in 0.1.54

Use an endpoint you are permitted to contact. Test the route before diagnosing authentication errors in the API client. Check the agent proxy switch separately.

1. Open Settings and select Network.
2. Choose a proxy mode and review the sign-in options.
3. Check agent settings and use Test connection to verify the route.

Choose system, no proxy or a manual proxy. Check any bypass list before testing a local address. Try the same destination with Test connection after a change.

The IDE uses these settings for its own HTTP operations. Git and NuGet maintain their own settings. In newer builds the agent proxy option controls whether sessions inherit proxy variables.

## Run only the selected SQL

[Watch the clip](clips/sql.mp4) · 29 seconds · Setup tour · Available in 0.1.19

Connect to a development database first. Enter `SELECT DB_NAME() AS CurrentDatabase` and verify the returned database before running a longer script.

1. Open SQL Server and choose a connection.
2. Check the server, database and authentication method.
3. Select a query before Execute. An empty selection runs the whole script.

For a read-only practice query, select the text and check the target above the editor. A selection executes alone. Without a selection the whole script runs. Messages retain the original line numbers.

GO batches in one execution share a connection. A separate execution gets a new one. A truncated grid limits display and CSV export, while later statements can still run. Use Cancel to interrupt execution.

## Find what keeps an object alive

[Watch the clip](clips/memory.mp4) · 71 seconds · Walkthrough · Available in 0.1.19

Capture after closing a view. The practice app in this clip opened and closed a few customer pages, and each page subscribed to a static event without unsubscribing.

1. Choose Tools › Memory profiler, pick the running app, and choose Capture.
2. Start with Findings: each one is a pattern to check, not a verdict.
3. Open Details and next steps, then choose the type to open one of its objects.
4. Compare Own with Retained: a small object can keep a large graph alive.
5. Open Why alive: each path runs from a root down to this object.
6. Choose Graph to follow the references back to the root.

You can also open a full dump instead of capturing a running app. Removing one reference may leave others intact, so check every path. Process working set and managed heap bytes measure different things. See [memory investigations](../memory-profiler.md).

## Compare two heap snapshots

[Watch the clip](clips/memory-diff.mp4) · 60 seconds · Walkthrough · Available in 0.1.19

Take a baseline after startup settles, exercise the same workflow several times, and capture again. Repeat after a suspected fix to see whether memory still grows.

1. Open Tools › Memory profiler, pick the app, and Capture once it has settled.
2. Choose Set baseline: the next captures are compared with this one.
3. Repeat the workflow a few times in the app, then Capture again.
4. Open Snapshots: each type shows how its count and size changed.
5. Choose Growing and My code to keep the types of your own code that grew.
6. Double-click a type that keeps growing to see its instances and owners.

A single increase can be warm-up, caching or objects awaiting collection. Repeat the same action and check for continuing growth. Keep captures private because they can contain application data.

## Locate a slow operation

[Watch the clip](clips/performance.mp4) · 61 seconds · Walkthrough · Available in 0.1.19

Record a short interval around the delay. In this clip, a practice app recalculates its order totals on the UI thread and looks up a tax rate for each order with a linear search.

1. Choose Tools › Performance profiler, pick the running app, and choose Record.
2. Make the delay happen once in the app, then choose Stop and analyze.
3. Read Findings: a UI freeze names the thread and how long it was busy.
4. Choose the evidence: every view narrows to that time on that thread.
5. Open the flame graph: the widest box of your code is where the time went.
6. Open Hot spots and select FindRate: the inspector shows who calls it.

You can also capture startup. Check whether the UI thread was working, waiting on a task or waiting on a lock: a wide frame alone does not establish why time elapsed. Sampled stacks can miss very brief work. See [reading trace results](../performance-profiler.md).

## Compare two performance traces

[Watch the clip](clips/performance-diff.mp4) · 43 seconds · Walkthrough · Available in 0.1.19

Record the same input, build configuration and interval on both sides. Check events as well as CPU samples when a method seems faster but the UI still stalls.

1. Start from the slow trace: Hot spots puts FindRate first.
2. After the change, record the same steps again, with the same build.
3. Open Compare and choose the earlier trace under Since.
4. The largest changes come first: FindRate's own time fell the most.

Inspect callers before assigning a cost to a shared utility. If runs disagree, check garbage collection, exceptions, lock contention and background activity. Repeat after warm-up, and keep both recordings so that another person can inspect the same range.
