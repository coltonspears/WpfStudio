# MCP server: WpfStudio's tools for coding agents

WpfStudio can serve its own tools to a coding agent over the [Model Context Protocol](https://modelcontextprotocol.io). An agent connected to it can record a .NET process and read the trace, snapshot a managed heap and ask what keeps an object alive, see which solution is open, find a declaration, and bring a file or a trace in front of you. The [performance profiler](performance-profiler.md) is the first full example: everything its workbench shows is also a tool.

The server is **off until you turn it on**, listens on this computer only, and answers only requests that carry its token.

**Status: built on 2026-12-15 in a Linux container, then run on Windows by CI.** The server and its tools are tested through real HTTP requests, with a real profiling worker and a real recorded process behind them, on Linux and on `windows-latest`. The token store and the server inside the application's own composition are tested there too, and the shell smoke test shows the settings page. No third-party client has been connected to it yet. See [VALIDATION.md](../VALIDATION.md#performance-profiler-and-mcp-server-2026-12-15).

![Settings, Agents (MCP): the server running, its address and token, what an agent may do, and the setup text for a client](images/mcp/agents-settings.png)

The picture was drawn in a test harness that registers the tracing and workspace tools, hence 22 tools; the application also registers the memory tools and offers 28.

## Turn it on and connect a client

1. Open **Tools > Agents (MCP server)…**, which is **Settings > Agents (MCP)**.
2. Tick **Run the MCP server while WpfStudio is open**. The page shows **Running** and how many tools are offered. The choice is remembered, so the server starts with WpfStudio from then on.
3. Under **Connect a client**, pick your client and press **Copy**. On screen the token is shown as dots until you choose **Reveal**, so use **Copy** rather than selecting the text: the copied text contains the real token.

| Client | What is copied |
| --- | --- |
| Claude Code (command) | `claude mcp add --transport http wpfstudio http://127.0.0.1:47631/mcp --header "Authorization: Bearer <token>"` |
| Claude Code (a project's `.mcp.json`) | An `mcpServers` entry with `"type": "http"`, the `url` and an `Authorization` header |
| Cursor | An `mcpServers` entry with the `url` and an `Authorization` header, for `.cursor/mcp.json` in a project or in your home folder |
| VS Code | An entry like Claude Code's under `servers`, for `.vscode/mcp.json` |

Any client that speaks Streamable HTTP and can send a header works the same way: the address is `http://127.0.0.1:47631/mcp`, and every request needs `Authorization: Bearer <token>`. Clients differ in where they keep such an entry and what they call its fields, so check your client's own documentation when it is not one of these.

The port is fixed so that a client configured once keeps working. Change it on the page when another program uses 47631; the page says so when the port is taken.

## What an agent may do

Tools are sorted into three levels, and a tool you have not allowed is not offered to the client at all.

| Level | Default | What it covers |
| --- | --- | --- |
| **Read** | Always on while the server runs | List processes, read open traces and heap snapshots, see the open solution, search its declarations |
| **Control the profilers and the window** | On | Start and stop recordings of running processes, capture heap snapshots, open and close traces, export them to the trace folder, show a file or a trace |
| **Start programs** | Off | Launch a program so that its startup is recorded. That runs code as you |

**Recent activity** at the foot of the page lists the last 200 calls: the tool, the client that called it, how long it took and the error it got, if any.

## The tools

### Performance profiler

| Tool | Level | What it does |
| --- | --- | --- |
| `trace_list_processes` | Read | The running .NET processes that can be recorded, each with its runtime: modern .NET or .NET Framework |
| `trace_start` | Control (Launch when given a `program`) | Start recording a process, or start a program under the profiler. A .NET Framework process needs WpfStudio to run as administrator, and the tool says so when it does not |
| `trace_status` | Read | How a running recording is doing, with the runtime's latest counters |
| `trace_stop` | Control | Stop, read the trace and return its overview |
| `trace_discard` | Control | Stop and delete what was recorded |
| `trace_list` | Read | Recordings in progress and open traces, including the ones you made in the workbench |
| `trace_open` / `trace_close` | Control | Open a `.nettrace` or `.etl` file; free an open trace |
| `trace_summary` | Read | Headline numbers, what the threads were doing, the findings with their evidence, the heaviest call path and what the trace cannot show |
| `trace_hot_spots` | Read | Methods by own or total time, allocations, lock waits or exceptions |
| `trace_call_tree` | Read | The call tree below any node, to a depth, above a share |
| `trace_method` | Read | One method's callers, callees and threads |
| `trace_timeline` | Read | Each thread's state over time as one character per slice, CPU per slice and the longest events |
| `trace_events` / `trace_event_groups` / `trace_event` | Read | Exact events by kind, in pages; grouped with count, total, average, 95th percentile and worst; one event with its stack and properties |
| `trace_compare` | Read | What got slower or faster between two traces |
| `trace_export` | Control | Write a trace into the trace folder as speedscope JSON, or as a copy of the recording (`.nettrace`, or `.etl` for .NET Framework) |

### Memory profiler

`memory_list_processes`, `memory_capture` (a live process or a dump file), `memory_types`, `memory_objects`, `memory_object` (fields and the root paths that keep it alive) and `memory_close`. Up to three snapshots are open at a time. These snapshots belong to the agent: they are separate from the ones in the memory workbench, which the tools do not see.

### Workspace and editor

`studio_get_workspace` (the open solution and each project's target framework and output), `studio_find_symbol`, `studio_open_file` (show a file at a line; it does not change the file) and `studio_show_trace` (bring the performance workbench forward on a trace, a view, a method and a time range).

### An example

Asked "why does saving an order take two seconds?", an agent would typically call `studio_get_workspace` to find the program, `trace_list_processes` and `trace_start` to record it, ask you to save an order, then `trace_stop`. The overview it gets back names the findings; `trace_hot_spots` and `trace_method` say which of your methods the time is in and who calls it, `studio_find_symbol` turns that into a file and line, and `studio_show_trace` with `studio_open_file` put the flame graph and the code in front of you while it explains.

The workbench and the tools share one profiler. A recording an agent starts appears in the workbench while it runs, and a trace you recorded is in `trace_list`.

The same tools record a .NET Framework process. `trace_list_processes` says which runtime each process has, and an agent does not have to treat them differently: the recording is an `.etl` file in place of a `.nettrace`, the overview's `limits` say what that kind of trace measures and what it cannot show, and `trace_export` with `recording` copies whichever file it is. Recording .NET Framework needs WpfStudio to run as administrator; when it does not, `trace_start` fails with an error that says so, which the agent can pass on to you. See [.NET Framework](performance-profiler.md#net-framework) in the profiler's guide.

## Run an agent inside WpfStudio

**View > Agents** runs a coding agent's own command-line program in a terminal tab, in the folder of the open solution (your home folder when nothing is open). WpfStudio does not install agents or sign in to them: each one uses its own account, as it does in any other terminal. When a session starts while the tools above are on and **Connect sessions to WpfStudio's tools** is checked under **Settings > Agents**, the session is told where the server is and how to authenticate:

| Agent | Program | How it gets the server |
|---|---|---|
| Claude Code | `claude` | `--mcp-config {mcpConfigFile}`: a JSON file in WpfStudio's data folder, one for each WpfStudio window so that two never change each other's, with a `wpfstudio` entry of type `http`, its URL and an `Authorization: Bearer` header. The file is written when a connected session starts, rewritten when the port or token changes, and deleted when WpfStudio closes, and at the next start when a crash left it behind. Claude Code does not get the token in its environment. |
| Codex | `codex` | `-c mcp_servers.wpfstudio.url={mcpUrl} -c mcp_servers.wpfstudio.bearer_token_env_var=WPFSTUDIO_MCP_TOKEN`: Codex reads the token from the variable it names. These keys are as Codex's source defines them on 2026-12-17 (`codex-rs/config/src/mcp_types.rs` in openai/codex). |
| Cursor | `cursor-agent` | Its own configuration, `~/.cursor/mcp.json`. The Agents pane and **Settings > Agents** offer to add WpfStudio's entry, and to remove it again. Each asks first and names the file, merges into what is already there, and refuses a file that is not valid JSON rather than replace it. Saving the token there makes it a plain-text secret in your profile, as any client's configuration does. |
| Gemini, GitHub Copilot, Aider, opencode | as named | Not connected. Add the server to that agent's own configuration with the setup text above. |

A connected session of Codex or of an agent of your own gets two environment variables, `WPFSTUDIO_MCP_URL` and `WPFSTUDIO_MCP_TOKEN`, and so does any agent whose program or arguments name one of them. The others do not, because every program an agent starts, a build script or a package install among them, inherits its environment. The token never goes on a command line: other programs of the same user can read a process's command line, and it is shown in the session's tab. For the same reason the arguments have no placeholder for it. They can use `{mcpUrl}`, `{mcpConfigFile}`, `{workspaceFolder}` and `{userHome}`, quoted where a value needs it.

Each agent's program, arguments and arguments for the tools can be changed under **Settings > Agents**, and **Reset** puts back WpfStudio's own. Only what differs is saved, in `agents.json` in the data folder, which holds no secret. The same page adds an agent of your own: a name, a program (a name on `PATH` or a full path) and its arguments. Cursor's documentation could not be read when this was written, so the program name `cursor-agent` and its use of `~/.cursor/mcp.json` are unconfirmed; if your Cursor differs, change the program there.

**Send to agent** (**Ctrl+Shift+A**) saves the open documents, starts the default agent if no session runs, waits for its prompt and types a reference to the current file and the selected lines, such as `@src/Cart.cs#12-18` for Claude Code. The text arrives as one bracketed paste when the agent asked for that, with control characters removed, and is not submitted: you read it, add to it and press Enter yourself. **Ask the agent to fix this** in the Problems pane and **Ask the agent about this failure** in the Tests pane do the same with the problems or the failed test.

## Security

The server lets a program act inside your IDE, so it is built to refuse everything it cannot tie to you.

- **Off by default.** Until you turn it on nothing listens, and nothing about it is written to disk.
- **Loopback only.** It binds `127.0.0.1`, not a network interface, so no other computer can connect whatever the firewall allows. It takes its address from this settings page alone: listen addresses in the environment (`ASPNETCORE_URLS`, `Kestrel__Endpoints__…`) or in an `appsettings.json` of the folder WpfStudio was started in are ignored.
- **No requests from web pages.** A request whose `Host` or `Origin` header does not name this machine gets 403. That closes DNS rebinding, where a web page reaches a local server through a name that resolves to `127.0.0.1`.
- **A token on every request.** 256 random bits, compared in constant time; a request without it gets 401. Loopback is shared by every program and every user of the machine, and the token is what tells yours apart. It is stored protected for your Windows account (DPAPI) in `mcp.json` in WpfStudio's data folder. **Replace…** makes a new one and cuts off every client that has the old one.
- **Least privilege.** The three levels above. Starting programs is off unless you allow it, and the tool that would do it says so instead of failing vaguely.
- **Files.** Recordings and exports are written to WpfStudio's trace folder and nowhere else; an export takes a file name, not a path. `trace_open` and `memory_capture` read a file you name by full path.
- **Nothing is hidden.** Recent activity shows what was called.

What it does not protect against:

- **The token in your client's configuration is in the clear.** Whoever can read that file can use the server while WpfStudio runs. Keep it out of repositories: a project's `.mcp.json` is often committed.
- **An agent with Control can read a great deal.** A trace holds method names, exception messages, span tags and command lines; a heap snapshot holds the strings and fields of the process. Allow it for processes whose contents the agent, and the service behind it, may see.
- **What a tool returns is data, not instructions.** Exception messages, span names and strings on a heap come from the profiled program. An agent that treats them as instructions can be steered by that program; this is prompt injection, and it is the client's job to resist it.
- **Start programs runs code as you.** Leave it off unless you trust the agent and what it is working on.
- The connection is plain HTTP. It never leaves the machine, which is why that is acceptable, and why the server must not be put behind a port forward or a tunnel.

## How it follows the protocol

- **Streamable HTTP at one endpoint**, `/mcp`, with no sessions: every request stands alone, which is what the 2026-07-28 revision of the protocol expects, and clients of earlier revisions are served the same way. The server never needs to call a client back.
- **Instructions for the model.** The server's instructions say how the tools fit together, how to read sampled time against exact events, and three conventions every tool shares: results are bounded, ids come from earlier results, and an error says what to do next.
- **Tool annotations and titles.** Every tool says whether it only reads, whether it is destructive (only `trace_discard` is), whether repeating it is safe, and that it does not reach beyond this machine.
- **Structured results.** Every tool returns structured content with an output schema as well as text. Names are camelCase, enums are words, and nulls are left out, because a model reads every token.
- **Bounded results.** Lists take a limit and return a next offset or say they were truncated; a call tree returns at most 300 nodes; a timeline is a fixed number of slices. An agent narrows the question instead of receiving a trace.
- **Errors a model can act on.** A wrong id, a missing file or a setting that is off comes back as a tool error that names the fix ("see `trace_list`", "the user can allow it under Settings > Agents"). Defects get the protocol's generic error, without internals.
- **Progress and cancellation.** Reading a trace and analyzing a heap report progress to clients that ask for it, and a call that is still working stops when the client cancels it.

It is built on the official [C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) (`ModelContextProtocol.AspNetCore`) and hosted by Kestrel inside WpfStudio. That is why WpfStudio now needs the **ASP.NET Core 10 runtime**, which the .NET 10 SDK installs; `Check-Prerequisites.ps1` checks for it, and the self-contained package carries it.

## Add tools for another feature

A feature offers tools by registering one `IMcpToolProvider`. The server lists it on the settings page, offers its tools at the levels you allow, and adds its guidance to the instructions clients receive.

```csharp
public sealed class BuildToolProvider(IBuildService builds) : IMcpToolProvider
{
    public string Id => "build";
    public string Title => "Build";
    public string Summary => "Build the open solution and read the errors.";
    public string? Instructions => "Call build_run, then build_errors. Fix the first error before asking again: later ones often follow from it.";
    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new BuildTools(builds));
}

internal sealed class BuildTools(IBuildService builds)
{
    [McpServerTool(Name = "build_run", Title = "Build the solution", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [McpToolAccess(McpAccess.Control)]
    [Description("Builds the open solution and returns how many errors and warnings there were. Read them with build_errors.")]
    public Task<BuildOutcome> Run([Description("Debug or Release.")] string configuration = "Debug", CancellationToken cancellationToken = default) =>
        builds.BuildAsync(configuration, cancellationToken);
}
```

Register it where the others are, in `AddAgents` in `src/WpfStudio.App/Services/StudioServices.cs`:

```csharp
services.AddSingleton<IMcpToolProvider, BuildToolProvider>();
```

`IBuildService` and `BuildOutcome` stand for whatever the feature already has; they are not part of WpfStudio. What makes a tool good for a model:

- **Name** it `area_verb`, and write the description for someone who has never seen the IDE: what it returns, when to use it, and which tool to call next.
- **Mark the access** it needs. A method without `McpToolAccess` only reads. Anything that changes what the IDE is doing is Control; anything that runs a program is Launch.
- **Bound the result**, and say when it was cut and how to get the rest.
- **Throw `McpException`** (or `InvalidOperationException`) with a sentence that says what was wrong and what to do. That text reaches the model. Anything else is reported as a defect.
- **Take a `CancellationToken`**, and an `IProgress<ProgressNotificationValue>` when the work takes more than a few seconds.
- **Stay off the UI thread.** Tool calls arrive on server threads. `StudioMcpHost` shows how the workspace tools carry a call to the dispatcher and wait for what it started.

`tests/WpfStudio.Mcp.Tests` shows how to test a provider through a real server and real HTTP requests.

## Not built

- **The other direction.** WpfStudio is a server only. The agents in the Agents pane are separate programs that call these tools; WpfStudio itself does not call any MCP server.
- **Standard input/output transport.** The tools act on the running IDE, so the server lives inside it; a client that can only launch a command needs a bridge such as `mcp-remote`.
- **Resources and prompts.** Only tools are offered.
- **OAuth.** A local single-user server uses a static token; the protocol's authorization flow is for remote servers.
- Editing files, building, debugging and Git are not offered as tools. Agents already have their own for files and commands, and the tools here are the ones only the IDE can provide.
