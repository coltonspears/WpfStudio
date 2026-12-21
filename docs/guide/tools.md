# Tools and profiling

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#tasks)

[Watch the full demo](walkthroughs/tools.mp4) · 5 minutes · All 9 topics in one narrated video

**In this chapter**

- [Set up a repeatable task](#set-up-a-repeatable-task)
- [Configure a coding agent](#configure-a-coding-agent)
- [Choose what an agent can do](#choose-what-an-agent-can-do)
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

[Watch the clip](clips/agents.mp4) · 28 seconds · Setup tour · Available in 0.1.19

Install and sign in to your chosen CLI first. Open the intended solution before starting a session and review any file content or diagnostics before sharing them.

1. Open Settings › Agents and choose the default program.
2. Check its executable, arguments and recent session settings.
3. Open Agents and start a new session for this workspace.

Use New session to start the selected CLI in the solution folder. Stop or restart an individual session without affecting the others. Check the working folder before sending the active file or a Problems selection.

If the command cannot start, verify the program path and sign-in in a terminal. Configure the MCP server separately if the agent needs IDE diagnostics or preview tools. See [agent setup](../mcp.md).

## Choose what an agent can do

[Watch the clip](clips/mcp.mp4) · 30 seconds · Setup tour · Additional options in 0.1.54

Use a trusted client and start with the minimum access your task requires. An agent can read unsaved work. Keep the token private and turn off the server when finished.

1. Open the Agents settings and locate the MCP server options.
2. Check the local address and token controls before connecting.
3. Review access levels before allowing builds or program launches.

The server starts disabled. Read access can include diagnostics and open documents. Control permits operations such as reviewed edits. Build and test and Start programs are separate opt-ins that also require Control.

Check client address, token and permitted level when a tool is unavailable. Build 0.1.54 expose affected tests, type relationships, build timing and code metrics. See the [permission guide](../mcp.md).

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

[Watch the clip](clips/memory.mp4) · 30 seconds · Walkthrough · Available in 0.1.19

Capture after closing a view. Locate a surviving view model and compare its own size with the memory it retains. A path to a root explains why it can survive collection.

1. Capture a snapshot and check the heap overview.
2. Choose a surviving instance. Inspect Why alive for retaining paths.
3. Open Graph to follow the references back to a root.

Open Tools › Memory profiler. Choose a running process and Capture or open a full dump. Compare own size with retained size, then inspect static fields, delegates and other root paths.

A small object can retain a large graph. Removing one reference may leave others intact. Process working set and managed heap bytes measure different things. See [memory investigations](../memory-profiler.md).

## Compare two heap snapshots

[Watch the clip](clips/memory-diff.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Take a baseline after startup settles. Exercise the same workflow several times and capture again. Repeat after a suspected fix to see whether retained memory still grows.

1. Select a baseline and the later capture.
2. Compare retained memory and inspect the change for a type.
3. Check the surviving instances and their ownership paths.

Select Snapshots, mark an earlier capture as the baseline, then compare type counts and retained sizes. Check a surviving instance and inspect paths through shared owners before proposing cleanup.

A single increase can be warm-up, caching or objects awaiting collection. Repeat the same action and check for continuing growth. Keep captures private because they can contain application data.

## Locate a slow operation

[Watch the clip](clips/performance.mp4) · 28 seconds · Walkthrough · Available in 0.1.19

Record a short interval around the delay. Inspect thread activity before assuming the delay is CPU time. Sampled stacks can miss very brief work.

1. Record the operation and look for a finding on the timeline.
2. Narrow the range to the interval where the delay occurred.
3. Open the flame graph and select a wide frame to inspect its stack.

Choose Tools › Performance profiler. Record a running application or capture startup. Reproduce the delay once and stop. Select the relevant time interval before inspecting the call tree or flame graph.

Check whether the UI thread was working, waiting on a task or waiting on a lock. A wide frame alone does not establish why time elapsed. See [reading trace results](../performance-profiler.md).

## Compare two performance traces

[Watch the clip](clips/performance-diff.mp4) · 29 seconds · Walkthrough · Available in 0.1.19

Record the same input, build configuration and interval on both sides. Check events as well as CPU samples when a method seems faster but the UI still stalls.

1. Sort Hot spots and inspect callers for an expensive method.
2. Check events in that interval for waits or exceptions.
3. Compare equivalent recordings and inspect the largest changes.

Capture before and after traces with comparable input and duration. Select the same operation and examine the change in inclusive and self time. Inspect callers before assigning a cost to a shared utility.

If runs disagree, check garbage collection, exceptions, lock contention and background activity. Repeat after warm-up. Preserve both recordings so that another person can inspect the same range.
