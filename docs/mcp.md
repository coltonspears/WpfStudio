# MCP server: WpfStudio's tools for coding agents

WpfStudio can serve its own tools to a coding agent over the [Model Context Protocol](https://modelcontextprotocol.io). An agent connected to it can record a .NET process and read the trace, snapshot a managed heap and ask what keeps an object alive, see which solution is open, find a declaration, and bring a file or a trace in front of you. It can also use what only the IDE has while it changes your code: the Problems list (compile errors of files that are not open and XAML binding errors included) without a build, the language service's view of the code (references, implementations, a rename that covers XAML), your open documents with their unsaved edits, the solution's build and tests, and the debugger. What it does shows up where you are looking: Output, Problems, Tests, the editor and the Debugger pane. The [performance profiler](performance-profiler.md) is the first full example: everything its workbench shows is also a tool.

The server is **off until you turn it on**, listens on this computer only, and answers only requests that carry its token.

**Status: built on 2026-12-15 in a Linux container, then run on Windows by CI.** The server and its tools are tested through real HTTP requests, with a real profiling worker and a real recorded process behind them, on Linux and on `windows-latest`. The token store and the server inside the application's own composition are tested there too, and the shell smoke test shows the settings page. No third-party client has been connected to it yet. See [VALIDATION.md](../VALIDATION.md#performance-profiler-and-mcp-server-2026-12-15).

![Settings, Agents: the server running, its address and token, what an agent may do, and the setup text for a client](images/mcp/agents-settings.png)

The picture was drawn in a test harness that registers the tracing and workspace tools, hence 22 tools, and before the Build and test level existed. The application registers every tool set below: 95 tools at the default levels, 101 with every level on.

## Turn it on and connect a client

1. Open **Tools > Agents > MCP server…** (in the command palette, **Agents and MCP server settings**), which is **Settings > MCP server**. What agents may do is on the **Permissions** page below it, the list of tools on **Tools**, and their calls on **Activity**.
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

Tools are sorted into four levels, and a tool you have not allowed is not offered to the client at all.

| Level | Default | What it covers |
| --- | --- | --- |
| **Read** | Always on while the server runs | List processes, read open traces and heap snapshots, see the open solution, search its declarations, read the Problems list, the tests and their results, the language service's answers, your open documents with their unsaved edits, the breakpoints and the debugger's state, a XAML view rendered to a picture, XAML problems, and the elements, properties and binding failures of an app running under Live XAML |
| **Control the IDE** | On | Start and stop recordings, capture heap snapshots, open, close and export traces, show a file or a trace, rename and format code, cancel a build or test run, set breakpoints and remove the ones the agent set, and continue, step, pause, stop and evaluate in a program being debugged |
| **Build and test** | Off | Build, rebuild, clean or restore the solution or a project, and run its tests. That runs the solution's build scripts and tests, which is your code |
| **Start programs** | Off | Launch a program so that its startup is recorded, or build the startup project and start it under the debugger. That runs code as you |

Build and test and Start programs need Control as well: they are greyed out on the page while it is off. Settings saved before the Build and test level existed load with it off.

The tools for quick actions, coverage, search, tasks, packages, Git and the API client sit at the same levels. **Read** also covers the quick actions at a place, the coverage result, Find in workspace, the tasks and their output, the packages, Git status, diffs and history, and the API client's saved requests. **Control the IDE** also covers applying a quick action through the change review, stopping a task and sending a saved API request whose method is `GET`, `HEAD` or `OPTIONS`. **Build and test** also covers running tests with coverage, and **Start programs** also covers running a task and sending a saved API request with any other method (`POST`, `PUT`, `PATCH`, `DELETE`…), which can change data on its server.

The tools for affected tests, code structure, code metrics, build timing and project structure mostly read. **Read** covers which tests the changes affect, the traits of tests, type hierarchies, callers, code metrics and Git hotspots, the newest build timing report, the project graph and references, and a project's settings. **Control the IDE** also covers applying a fix to every place a diagnostic is reported, through the change review. **Build and test** also covers running the affected tests from `tests_affected`.

Beside the levels, one more setting, **Agents may save open documents**, decides whether a tool may write the editor's unsaved edits to disk. It is off by default, and settings saved before it existed load with it off. Saving replaces what was on disk with text you may not have meant to keep, so while it is off:

- `editor_save_all` is refused and says which setting to turn on.
- `build_run`, `tests_run` and `debug_start` run when nothing is unsaved, and otherwise are refused, naming the unsaved documents and the setting. They do not build what is on disk while the editor holds newer text.
- `code_format` and `code_rename` make their change in the editor and leave it unsaved, and say so.

With it on, these tools save as the IDE's own commands do: a file that already had unsaved edits before a rename or a format is still left unsaved.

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
| `benchmarks_list` | Read | The solution's BenchmarkDotNet benchmarks, found in the source without a build: for each method its class, the `--filter` that runs it alone, whether it is the baseline, its parameters and arguments, and why BenchmarkDotNet would refuse its class |
| `benchmarks_run` | Build | Run one project's benchmarks, or the classes and methods named, with `dotnet run -c Release`, a job (dry, short, medium, default) and the memory diagnoser; waits up to `waitSeconds` (at most 600) and returns the results compared with the pinned baseline or the previous run, else the run's id |
| `benchmarks_results` | Read | A run from the history (the latest, a project's latest, or one by id): `running` while it goes on, then each benchmark's mean, error, allocations and ratio, what got slower or faster beyond the threshold and both runs' error, and allocation increases; at most 50 regressions and 200 results a page |

### Memory profiler

`memory_list_processes`, `memory_capture` (a live process or a dump file), `memory_types`, `memory_objects`, `memory_object` (fields and the root paths that keep it alive) and `memory_close`. Up to three snapshots are open at a time. These snapshots belong to the agent: they are separate from the ones in the memory workbench, which the tools do not see.

### Workspace and editor

`studio_get_workspace` (the open solution and each project's target framework and output), `studio_find_symbol`, `studio_open_file` (show a file at a line; it does not change the file) and `studio_show_trace` (bring the performance workbench forward on a trace, a view, a method and a time range).

### Build

| Tool | Level | What it does |
| --- | --- | --- |
| `build_run` | Build and test | Build, rebuild, clean or restore the solution or one project (by name or path) in a configuration, through the IDE: unsaved documents are saved first when **Agents may save open documents** is on, and otherwise the build is refused while one is unsaved; Output and Problems show it, and it is refused, not queued, while another build, test run or launch is going on. Returns success, exit code, duration, the error and warning counts and up to 200 diagnostics, errors first. Reports progress; cancelling the call cancels the build |
| `build_cancel` | Control | Cancel whatever build, test run or launch is going on, as the IDE's Cancel button does |
| `build_status` | Read | Whether the IDE is busy and with what, the configurations and the selected one, and how the last `build_run` ended |

### Problems

| Tool | Level | What it does |
| --- | --- | --- |
| `problems_list` | Read | What the Problems pane holds, each row marked `live` (the language service's compile errors, files that are not open included), `xaml` (XAML analysis: binding paths, resources) or `build`. Filters by severity, file or folder, project, code, text and origin; paged. Before reading it has the language service read files changed on disk and waits, up to `waitForAnalysisMs` (5 s by default), until analysis is idle; `analysisComplete` says whether it was. This is how an agent learns whether its edit compiles without a build |
| `code_diagnostics` | Read | One C# or XAML file analysed now. An open file is analysed from the editor, unsaved edits included, with warnings and suggestions. A closed XAML file is analysed from disk in full; a closed C# file lists its compile errors only, and the note says how to get the rest |

### Tests

| Tool | Level | What it does |
| --- | --- | --- |
| `tests_list` | Read | The solution's xUnit, NUnit and MSTest tests as the Tests pane has them, found in the source without a build: project, class, method, file, line, last outcome and traits (such as `Category: Slow`); filters, `trait` among them, and pages |
| `tests_affected` | Read; Build and test with `run` | The tests the changed files can affect, as **Run affected tests** works them out: tests in a changed file, tests whose code uses a changed type, and the tests of projects that depend on a project whose XAML, resources or project file changed. Unsaved edits count as changed. `since` is `last_test_run` or `last_commit` (without it, what the Tests pane is set to). Returns the tests with file, line, last outcome and traits, the changed files (at most 50) and which projects were narrowed by the language service, at most `max` (100 by default, at most 1,000). With `run` it also runs them through the Tests pane as `tests_run` does, which needs the Build and test level; without that level a call with `run` is refused |
| `tests_run` | Build and test | Run all tests, or projects, classes and methods by name, or only those that failed, through the Tests pane, where you watch the run. Waits for the end by default with progress, and returns the totals and each failure's message and first stack lines; a failed build returns its errors instead. `wait: false` returns once the run has started. `repeat` (1 to 100, 1 by default) runs the same tests that many times after one build, as **Run until failure** does while `stopOnFailure` is true (the default) and as the flaky check does when it is false, and adds how many runs ended, the first run that failed and, for each test, how often it passed, failed and was skipped, with its first failure (at most 100 tests, the lowest pass rate first) |
| `coverage_run` | Build and test | Run all tests, or projects, classes and methods by name, with coverage, as **Run all tests with coverage** does. The result shows in the Tests pane and beside the code; the call returns the total line coverage |
| `coverage_summary` | Read | The coverage result the IDE holds, whoever ran it: when it ran, the total, each project, and each file least covered first, paged |
| `coverage_file` | Read | One file's coverage: the lines no test ran and the lines with branches not taken, as ranges such as `12-30`, and whether the file changed since the run |
| `tests_results` | Read | What each test did when it last ran, whoever ran it, failures first, paged; with `test` set to `Class.Method`, the whole message, stack trace and output of one |
| `tests_cancel` | Control | Stop the test run, including the build before it |
| `uitest_record_start` | Control | Start recording a UI test in the app running with inspection: clicks, typing, list and combo box choices, check boxes, shortcuts and windows become steps, after the steps recorded before unless `clear` is set. A password box is recorded as a step that reads an environment variable, never its text |
| `uitest_record_stop` | Control | Stop recording and list the steps, as `uitest_steps` does |
| `uitest_steps` | Read | The recorded steps, paged: what each did, how a test finds its element (AutomationId, x:Name, a name or text with the control type, or a position), whether that is strong or weak, and where the element is written in XAML |
| `uitest_generate` | Read | The steps as a C# test class for a test project of the solution, with FlaUI or plain UI Automation and the project's xUnit, NUnit or MSTest; writes no file |

### Quick actions, search, tasks, packages, Git and the API client

| Tool | Level | What it does |
| --- | --- | --- |
| `code_actions` | Read | The fixes and refactorings Ctrl+. offers at a place in a C# file, or over a range, each with an id, a title and a kind (`fix` or `refactor`). An id stands for that version of the file only |
| `code_apply_action` | Control | Apply one by its id. The change opens in the IDE's change review and the call waits for your answer; it is refused, changing nothing, when the file changed since the list. Changed files are saved as for `code_rename` |
| `search_text` | Read | Find in workspace: plain text or a regular expression, case, whole word, include and exclude globs. Open files are searched with their unsaved edits; bin and obj never are. Returns file, line, column and the line, paged, up to the Search pane's 2,000 lines. The Search pane is left as it was |
| `tasks_list` | Read | The tasks of `.vscode/tasks.json`, `.wpfstudio/tasks.json` and your profile, with what each runs, its group, where it is defined and how its latest run went |
| `tasks_run` | Start programs | Run a task as the Tasks pane's Run does, in its own terminal tab. Waits for the end by default and returns the exit code, the last lines of output as plain text and the compiler problems it printed; a background task is done once started. A task already running is refused |
| `tasks_status` | Read | A task's latest run, whoever started it: state, exit code, the last lines of output and its problems |
| `tasks_cancel` | Control | Stop a running task and the dependencies it waits for, as the pane's Stop does |
| `logs_list` | Read | The log files of a project's app (the startup project by default), as **Debug > App logs…** finds them: its build output and the logs folders under it, the files Serilog's settings in `appsettings*.json` and `NLog.config` name, and its folders in `%LOCALAPPDATA%` and `%APPDATA%`. Rolling files are one set, newest first; each has its size and last write time, and those written since WpfStudio last started the app come first |
| `logs_read` | Read | A log file's entries: time, level, category, message, exception (cut at 4 KB) and up to 20 properties. Only a file `logs_list` found, or one under the solution folder, is read; any other path is refused and the answer says why. Filters: lowest level, text or a regular expression, category, `since` and `until` (a time, or 30s, 15m, 2h, 1d back), and this run. Returns the newest 100 matches (at most 500), or with `groups` the messages that repeat most, with counts by level and `truncated` when anything was left out; a file over 64 MB is read from its end |
| `packages_list` | Read | The NuGet packages of each project, requested and resolved, read from restore output without a network call, with the newest version, deprecation and vulnerabilities the Packages pane's own checks found. Filters by project, id, outdated or flagged; paged |
| `git_status` | Read | The branch, its upstream and how far ahead and behind it is, an operation in progress, and each changed file with what is staged and what is not |
| `git_diff` | Read | Unified diffs of changed files, of the working tree or of what is staged, one file or all of them up to about 200,000 characters, each cut at `maxChars`. Only files Git reports as changed |
| `git_log` | Read | Commits of the current branch, newest first, paged |
| `api_requests_list` | Read | The API client's saved requests with their ids, method, URL as saved, collection and folder, and the environments with the active one |
| `api_send` | Control; Start programs for a method other than `GET`, `HEAD` or `OPTIONS` | Send a saved request with an environment, as the API client's Send does: tests run, captures are stored and the request goes into the history. Returns the status, headers, the body cut to `maxBodyChars`, and the tests' results. Secret variables and credential headers are never returned |
| `api_contract_check` | Read; Control for `mode: send`; Start programs for `includeUnsafe` | Check a collection of the API client against an OpenAPI 3.0 or 3.1 description: the one it was imported from, or a `.json`, `.yaml` or `.yml` file under the solution folder; an address is never fetched. Each saved request is matched to its documented operation, and its latest response in the history (`mode: history`, the default, which sends nothing) or one it gets now (`mode: send`, `GET`, `HEAD` and `OPTIONS` only unless `includeUnsafe`) is checked for a documented status, content type, required headers and a JSON body that fits the schema. Returns each request's outcome and findings (JSON pointer, rule, expected, actual, severity), the operations no request calls, and totals; `maxRequests`, `maxFindingsPerRequest` and `problemsOnly` bound the lists, and a note says what was left out. Secret variables and credentials show as `{{name}}` or `(redacted)`. Captures run on copies and are not stored |

The Git tools read only: nothing commits, pushes, checks out or discards. `api_send` sends a request to its server. It is offered with Control, but at that level it sends only a request whose saved method is `GET`, `HEAD` or `OPTIONS`; any other method can change data on its server, and the tool refuses it before anything is sent, saying that you can allow it by turning on Start programs. The method is the one saved with the request, whatever its case, never one the agent passes. What it returns has every secret variable's value replaced by its `{{name}}`, as the API client's export does, and the values of the sign-in (token, password, API key, OAuth token) and of credential headers (`Authorization`, cookies, and any header whose name says key, token, secret, session or auth) replaced by `(redacted)`, in the headers, the body, the address and the test messages alike. That includes what the send itself made secret: a token renewed on the way, its new refresh token, a value a capture stored in a secret variable, and the cookies held for the address.

### Code analysis

Every tool here takes a place (path, line and column, all 1-based) or a `symbol` name such as `Checkout`, `Cart.Checkout` or `Shop.Orders.Cart`; when a name matches several declarations, the error lists them. `studio_find_symbol` searches declarations by part of a name.

| Tool | Level | What it does |
| --- | --- | --- |
| `code_outline` | Read | The namespaces, types and members of a C# file, with kinds, types and positions |
| `code_definition` | Read | Where the symbol at a place is declared, from C# or XAML |
| `code_references` | Read | Every use of a symbol across C# and XAML, grouped by file with the line's text, paged. Exact: namesakes are not included |
| `code_implementations` | Read | What implements an interface or member, or overrides a virtual one |
| `code_symbol_info` | Read | The signature and documentation the editor's hover shows, also for framework and package symbols |
| `code_type_hierarchy` | Read | A type's base types, the type, what derives from it or implements it and its interfaces, as **Type hierarchy** shows them: relation, depth and parent row, file and line or assembly, and the members that override or implement. At most `max` rows (200 by default, at most 1,000) in tree order |
| `code_callers` | Read | The calls to a method, constructor, property or event across the solution, as **Find callers** lists them: the calling member, file, line, column, the line of source and the interface or base member a call goes through. At most `max` (100 by default, at most 500) |
| `code_metrics` | Read | Maintainability index, cyclomatic complexity, depth of inheritance, class coupling and lines, as the **Code metrics** view calculates them, for the solution, one `project` or the types of one `.cs` file, at `level` project, namespace, type or member, with the view's attention mark under your thresholds. `sortBy` maintainability, complexity, coupling or lines; `onlyAttention`. With `hotspots` it also reads twelve months of Git history and ranks members (or types) by complexity times changes. At most `max` rows and as many hotspots (50 by default, at most 500). Large solutions take a while |
| `code_rename` | Control | Rename a symbol and every use, XAML bindings and event handlers included. Without `apply` it returns the plan: files, edit counts and warnings. With `apply` the IDE shows you its change review, as for its own rename, and the call waits for your answer; once you accept, the changed files are saved when **Agents may save open documents** is on, except those that already had unsaved edits, and otherwise left unsaved in tabs. The result lists every file with whether it was saved and why a save failed, and a save goes on even if the agent cancels the call. **Undo last workspace edit** takes the whole rename back |
| `code_format` | Control | Format a C# or XAML file as **Format document** does, in the editor where you see it, then bring back the document you were in. It is saved only when **Agents may save open documents** is on and it had no unsaved edits. When formatting cannot run, such as while the language service is not running, the call fails and says why |
| `code_fix_all` | Control | Apply the fix for one diagnostic `id` (`IDE0005`, `CA1822`…) to every place it is reported in a `document`, `project` or `solution`, as Ctrl+.'s **Fix all** does. It finds a place the diagnostic is reported (in `path`, else from the Problems list), takes the fix-all offered there and shows the change in the change review, waiting for your answer. When several fixes are offered, the error lists them and `title` chooses one. A fix-all entry does not say which diagnostic it belongs to, so the tool prefers a place where no other diagnostic is reported; where another one shares the place, it applies nothing until `title` names the fix, and the error lists the diagnostics and the fixes. Changed files are saved as for `code_rename`; the result lists them, at most `max` (200 by default, at most 500) |

The rename asks you rather than applying directly. A rename touches files across the solution, including XAML the agent may never have read, and the review is the IDE's own: it shows each change, refuses when a file changed in the meantime, and keeps the whole edit undoable. An agent that only wants to know what a rename would do asks for the plan, which changes nothing.

### Build timing and project structure

These read what the IDE already holds or what is on disk. None of them builds, restores or changes a project file.

| Tool | Level | What it does |
| --- | --- | --- |
| `build_timing` | Read | The newest timed build of the open solution, from **Build > Build with timing report**: how it ended and how long it took, restore time, each project with its time, share and whether it was built or up to date, the slowest targets and tasks over every project, the report's findings and how it compares with the previous timed build. At most `max` projects, targets and tasks (20 by default, at most 200). When no timed build is kept, the error says to run one |
| `project_dependencies` | Read | Without `project`, every loaded project with what it references and what references it. With `project`, its project and package references with the versions restore chose and whether each is used, appears unused or cannot be told and why (`checkUse`, on by default), and the packages they bring in, from the last restore. With `package` as well, every way that package reaches the project, shortest first. At most `max` (100 by default, at most 500) |
| `project_properties` | Read | A project's settings as the **Project properties** form reads them from the project file on disk: page, name, value and where the value comes from (`project`, `inherited` from `Directory.Build.props`, `conditioned`, `complex`, or `not_set` with `includeNotSet`), filtered by `page`. Also the names of the launch profiles, never their environment variables or command lines. Credentials in a value or its note are shown as `(redacted)`: the user information of every address, such as a package feed's, whatever characters it holds; the values of `Password`, `Pwd`, `User ID`, `Uid`, `AccountKey`, `SharedAccessKey`, `ClientSecret`, `ApiKey`, `ClearTextPassword` and similar keys; and the value after `--password`, `--api-key`, `--token` and similar options |

### Open documents

| Tool | Level | What it does |
| --- | --- | --- |
| `editor_state` | Read | The open documents and which have unsaved edits or changed on disk, the one in front, the caret and the selection with its text |
| `editor_read` | Read | A file's text as the editor has it, unsaved edits included, or from disk when it is not open; a line range; at most 2,000 lines or 100,000 characters per call, with the line to go on from |
| `editor_save_all` | Control | Save every document with unsaved edits, as **Save all** does, and say which were written. Only with **Agents may save open documents** on |

### Debugger

The debugger is the IDE's own, for .NET 5 and later. What the tools set and step, you see in the editor and the Debugger pane.

| Tool | Level | What it does |
| --- | --- | --- |
| `debug_state` | Read | Not running, running or stopped; when stopped, why, the exception, the thread, the call stack with files and lines, and one frame's locals, one level deep |
| `debug_variables` | Read | The members of a local, by the reference `debug_state` gave, paged |
| `debug_breakpoints` | Read | The breakpoints, yours and the agent's, with condition, hit count rule, tracepoint message, whether the debugger placed them and how often they were hit |
| `debug_set_breakpoint` / `debug_remove_breakpoint` | Control | Set a breakpoint on a line of a C# file, with a condition, a hit count rule (`5`, `>=5`, `%5`) or a log message. On a line that already has one, only the fields the agent passes change, and the result says the breakpoint was already there. The agent removes only breakpoints it set through the server since it started; any other is refused unless the agent passes `force`, which its instructions keep for when you asked |
| `debug_continue` / `debug_step` / `debug_pause` | Control | Run on, step over, into or out, or pause, then return where the program stands after a short wait |
| `debug_evaluate` | Control | Evaluate a C# expression in a frame of the stopped program. It runs in your program, so a call has its side effects there |
| `debug_stop` | Control | End the session, and the program the debugger started. From a process you attached to, the debugger detaches, and the process runs on |
| `debug_start` | Start programs | Build the startup project and start it under the debugger, as F5 does, and return once it runs or has stopped. It saves first when **Agents may save open documents** is on, and is refused while a document is unsaved otherwise |

### WPF views

These tools let an agent see the view it is changing, and document it. None starts, stops or changes your application. `xaml_sample_values` and `xaml_usage_video` can write files into your repository; the others only read.

| Tool | Level | What it does |
| --- | --- | --- |
| `xaml_preview_render` | Read | Render a `.xaml` file of the open solution as the designer does and attach the picture as a PNG, with the render's errors and warnings, the elements it has and where its design-time data came from. The text is the editor's when the file is open, unsaved edits included. `source` mode (the default) uses the project's last build for its own types; `compiled` mode activates the built view with its code-behind. Optional `width` and `height` (32 to 2,048 pixels; without them the view's `d:DesignWidth` and `d:DesignHeight`, else 960 by 640) and a `scenario` from the project's `wpfstudio.preview.json`. `state`, `items` and `seed` choose the [generated data](xaml-preview-scenarios.md#sample-states-and-values): an empty, loading or failed view, the number of rows, and which values. A picture over 3 MB is left out, and the result says to ask for a smaller one |
| `xaml_usage_describe` | Read | What a [usage video](control-showcase.md) can do with a view, or with a control of its project shown in a line of markup: a picture, the parts that can be clicked, typed into or selected in with the names to call them by, the control's properties, the properties of its data, the voices installed, and the script and page made before |
| `xaml_usage_video` | Control | Play steps in a fresh view and make a narrated video of them, with captions, a picture of each step and a page about the control, in `docs/controls/<name>` beside the solution. `steps` holds what is said and done in each; what is left out stays as the last script had it. Returns which steps could not be done and why, and one picture with the end of every step. Sends progress for each step |
| `xaml_sample_values` | Control | List the members a view shows from generated data, with their types and values, and write better values for some into the project's [`wpfstudio.samples.json`](xaml-preview-scenarios.md#sample-states-and-values) |
| `xaml_diagnostics` | Read | XAML problems from the IDE's analysis, each with file, line, rule, severity and a category: `binding` (a path the DataContext does not have), `resource` (a key that cannot be resolved, duplicates, cycles), `accessibility` (the `WSA` rules), `unused` (namespace aliases), `syntax` (markup and XAML compiler errors) or `other`. For one file it analyses that file now; for a folder, or with no path, it lists what the Problems pane holds for the solution's XAML files. Errors first, filtered and paged |
| `wpf_key_map` | Read | The keyboard map of the WPF app the solution builds, read from its XAML and C# without a build (open files as the editor has them): `KeyBinding` and `MouseBinding` in markup and code, the gestures of the app's own routed commands, WPF's commands' gestures where a `CommandBinding` takes them up, menu `InputGestureText` and access keys, each with what it does, file, line and where it works. Also their problems (the `XAMLKEY` rules and `WSA005`), each with a fix. `project` and `root` narrow it to a project or a window or view, `findingsOnly` leaves the keys out, and `freeWith` (`Ctrl`, `Ctrl+Shift`, `none`...) returns which of A–Z, 0–9 and F1–F12 are free with those modifiers and what uses the others. At most 300 keys and 100 problems; `truncated` says when something was left out |
| `live_visual_tree` | Read | The element tree of the app running under Live XAML, read fresh, as the pane's **Refresh** does: id, type, `x:Name`, child count, bounds, window and the XAML line the element came from when the build recorded it. Bounded by `depth` (6 by default) and `maxNodes` (150 by default, at most 1,000); `root` drills into an element, `search` finds elements by type or name at any depth, `logical` switches to the logical tree |
| `live_property` | Read | One element's dependency properties: value, type, where the value comes from (`Local`, `Style`, `Template`, `Inherited`, `Default`, ...) and, for a bound property, the binding's path, status and source type. Properties with their default value are left out unless asked for; bound ones come first. At most 300 |
| `live_binding_failures` | Read | The bindings that fail in the running app, as the Live XAML pane tracks them: element and its id, property, path, the source type and why it fails, and whether it fails now (`active`), has not been read since it failed (`not_observed`) or was read healthy again (`resolved`, only when asked). Also the latest binding errors of the app's own trace output |

When no app runs under Live XAML the three `live_` tools return a note saying so, and that the user starts one with **Debug > Run with XAML inspection**, rather than an error. While the app is paused in the debugger they return the tree read before it stopped, and `live_property` asks the agent to continue it first.

The agent's renders run in a preview process of their own, so the view in your designer is never replaced by one an agent asked for. The process starts at the first render and stops after five minutes without one. Like the designer, a render loads the project's built assembly into that process, so the constructors of your own controls run there (and in `compiled` mode, the view's code-behind).

The Live XAML tools read what the Live XAML pane holds and refresh it as its **Refresh** button does. An element is read at the pane's own tree revision, so what you have selected in the pane, and a property you are editing there, stay valid; while you are applying a property change, `live_property` asks the agent to try again in a moment.

### Checking a view

A typical round, after an agent changed `CartView.xaml`:

1. `xaml_diagnostics` with `path` set to the file: a binding to `Totl` where the view model has `Total` shows up as a `binding` row at its line, before anything is built.
2. `xaml_preview_render` on the file: the agent looks at the picture and the warnings, for instance a brush key that resolves to nothing. If the view uses types the agent also changed in C#, it builds first (`build_run`), since the preview uses the last build. With `scenario` it sees the view with the sample data the project declares, such as an empty and a full cart.
3. If you run the app with **Debug > Run with XAML inspection**, `live_binding_failures` lists what fails at run time with real data, `live_visual_tree` with `search` finds the element by name, and `live_property` shows why it looks as it does: a `Margin` set by a `Style`, a `Visibility` that is `Collapsed` through a binding.

The agent cannot click through your app or change a property in it; it asks you to do what it needs, and reads again.

### The loop an agent follows

The server's instructions tell a model how these fit together:

1. `editor_state` first when you are working in the IDE: a document with unsaved edits is read with `editor_read`, and the agent asks you to save it before it changes that file, or calls `editor_save_all` when you allowed it to save.
2. After an edit, `problems_list` or `code_diagnostics` say whether the code compiles, without a build.
3. `build_run` builds for real, and `tests_run` runs the tests; `tests_results` has the failures in full.
4. For a failure the code does not explain: `debug_set_breakpoint`, `debug_start`, then `debug_state` and `debug_evaluate` where it stops.

Without Build and test, an agent still knows from `problems_list` whether its edit compiles, and the tools tell it that you can allow building and testing under **Settings > Agents**.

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

**History** reads the conversations where each agent keeps them, and never writes there: `~/.claude/projects` (or `CLAUDE_CONFIG_DIR`), `~/.codex` (or `CODEX_HOME`), `~/.cursor`, `~/.copilot` and opencode's database. Resuming starts the agent in the conversation's own folder with that agent's own option:

| Agent | Resumes with |
|---|---|
| Claude Code | `--resume <id>`; a new session gets its id from WpfStudio with `--session-id <id>` |
| Codex | `resume <id>` |
| Cursor, GitHub Copilot | `--resume <id>` |
| opencode | `--session <id>` |
| Gemini, Aider, agents of your own | Not resumed |

Only Claude Code takes an id from WpfStudio. The others choose their own, and WpfStudio finds a tab's conversation by its folder and the time it began. When two sessions of the same agent run in one folder and either could have begun it, WpfStudio doesn't guess: the tabs keep the agent's name, and the conversation is resumed from **History**.

**Read** and **Continue with** write the conversation as Markdown into `agent-conversations` in WpfStudio's data folder, never into your repository, and files there older than a week are deleted the next time one is written. For another agent only the last 200,000 characters are written. A conversation can hold whatever you or a command printed in it, secrets included, so read it before you share it. Which tabs were open is kept in `agent-sessions` in the data folder: the agent, the conversation's id, its title and its folder, not what was said.

## Security

The server lets a program act inside your IDE, so it is built to refuse everything it cannot tie to you.

- **Off by default.** Until you turn it on nothing listens, and nothing about it is written to disk.
- **Loopback only.** It binds `127.0.0.1`, not a network interface, so no other computer can connect whatever the firewall allows. It takes its address from this settings page alone: listen addresses in the environment (`ASPNETCORE_URLS`, `Kestrel__Endpoints__…`) or in an `appsettings.json` of the folder WpfStudio was started in are ignored.
- **No requests from web pages.** A request whose `Host` or `Origin` header does not name this machine gets 403. That closes DNS rebinding, where a web page reaches a local server through a name that resolves to `127.0.0.1`.
- **A token on every request.** 256 random bits, compared in constant time; a request without it gets 401. Loopback is shared by every program and every user of the machine, and the token is what tells yours apart. It is stored protected for your Windows account (DPAPI) in `mcp.json` in WpfStudio's data folder. **Replace…** makes a new one and cuts off every client that has the old one.
- **Least privilege.** The four levels above. Building and testing, and starting programs, are off unless you allow them, and a tool that needs them says so instead of failing vaguely.
- **Files.** Recordings and exports are written to WpfStudio's trace folder and nowhere else; an export takes a file name, not a path. `trace_open` and `memory_capture` read a file you name by full path. The build, problems, tests, code, editor, debugger and XAML tools take only paths inside the folder of the open solution, and refuse any other, including a path through a link or junction that leads out of the folder.
- **Project settings.** `project_properties` returns launch profiles by name only, since their environment variables and command lines can hold secrets, and replaces with `(redacted)` the user information of any address in a setting, the values of connection-string and NuGet keys that hold a password, key or login, and the values of options such as `--password` and `--api-key`. An address's user information is found by where it ends rather than by which characters it holds, so a little more than the credential may be hidden, never less. A bare `-p` followed by a value is left alone, because it is also MSBuild's property switch. It never reads user secrets.
- **Nothing is hidden.** Recent activity shows what was called.

What it does not protect against:

- **The token in your client's configuration is in the clear.** Whoever can read that file can use the server while WpfStudio runs. Keep it out of repositories: a project's `.mcp.json` is often committed.
- **An agent with Control can read a great deal.** A trace holds method names, exception messages, span tags and command lines; a heap snapshot holds the strings and fields of the process. Allow it for processes whose contents the agent, and the service behind it, may see.
- **What a tool returns is data, not instructions.** Exception messages, span names and strings on a heap come from the profiled program. An agent that treats them as instructions can be steered by that program; this is prompt injection, and it is the client's job to resist it.
- **Build and test runs your code.** A build runs the solution's MSBuild targets and a test run its tests, whatever they do. Turn it on for solutions you trust, while you trust the agent working on them.
- **Start programs runs code as you.** Leave it off unless you trust the agent and what it is working on. That includes `tasks_run`, which runs whatever command a tasks file names, and a repository's `.vscode/tasks.json` comes with the repository.
- **`api_send` talks to servers.** An agent cannot name a server or set a variable: it chooses one of your saved requests and one of your environments, and the request goes where those point, with your environments' credentials. With Control it can send only a `GET`, `HEAD` or `OPTIONS` request; any other method needs Start programs as well. Credentials are left out of what it reads back, but the request itself goes out as you.
- The connection is plain HTTP. It never leaves the machine, which is why that is acceptable, and why the server must not be put behind a port forward or a tunnel.

## How it follows the protocol

- **Streamable HTTP at one endpoint**, `/mcp`, with no sessions: every request stands alone, which is what the 2026-07-28 revision of the protocol expects, and clients of earlier revisions are served the same way. The server never needs to call a client back.
- **Instructions for the model.** The server's instructions say how the tools fit together, how to read sampled time against exact events, and three conventions every tool shares: results are bounded, ids come from earlier results, and an error says what to do next.
- **Tool annotations and titles.** Every tool says whether it only reads, whether it is destructive (only `trace_discard` is), whether repeating it is safe, and that it does not reach beyond this machine.
- **Structured results.** Every tool returns structured content with an output schema as well as text. Names are camelCase, enums are words, and nulls are left out, because a model reads every token.
- **Bounded results.** Lists take a limit and return a next offset or say they were truncated; a call tree returns at most 300 nodes; a timeline is a fixed number of slices. An agent narrows the question instead of receiving a trace.
- **Errors a model can act on.** A wrong id, a missing file or a setting that is off comes back as a tool error that names the fix ("see `trace_list`", "the user can allow it under Settings > Agents"). Defects get the protocol's generic error, without internals.
- **Progress and cancellation.** Reading a trace, analyzing a heap, a build, a test run and starting the debugger report progress to clients that ask for it, and a call that is still working stops when the client cancels it; a cancelled build or test run is cancelled in the IDE too.

It is built on the official [C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) (`ModelContextProtocol.AspNetCore`) and hosted by Kestrel inside WpfStudio. That is why WpfStudio now needs the **ASP.NET Core 10 runtime**, which the .NET 10 SDK installs; `Check-Prerequisites.ps1` checks for it, and the self-contained package carries it.

## Add tools for another feature

A feature offers tools by registering one `IMcpToolProvider`. The server lists it on the settings page, offers its tools at the levels you allow, and adds its guidance to the instructions clients receive.

```csharp
public sealed class GitToolProvider(IGitService git) : IMcpToolProvider
{
    public string Id => "git";
    public string Title => "Git";
    public string Summary => "See what changed in the working tree.";
    public string? Instructions => "Call git_status before committing anything, and show the user what it lists.";
    public IReadOnlyList<StudioMcpTool> CreateTools(StudioMcpOptions options) => StudioMcpTools.FromObject(new GitTools(git));
}

internal sealed class GitTools(IGitService git)
{
    [McpServerTool(Name = "git_status", Title = "Changed files", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists the files that changed in the working tree, each with its state. Use it before committing.")]
    public Task<GitStatus> Status(CancellationToken cancellationToken = default) => git.StatusAsync(cancellationToken);
}
```

Register it where the others are, in `AddAgents` in `src/WpfStudio.App/Services/StudioServices.cs`:

```csharp
services.AddSingleton<IMcpToolProvider, GitToolProvider>();
```

`IGitService` and `GitStatus` stand for whatever the feature already has; they are not part of WpfStudio. What makes a tool good for a model:

- **Name** it `area_verb`, and write the description for someone who has never seen the IDE: what it returns, when to use it, and which tool to call next.
- **Mark the access** it needs. A method without `McpToolAccess` only reads. Anything that changes what the IDE is doing is Control; building or running the solution's tests is Build; anything that starts a program is Launch.
- **Bound the result**, and say when it was cut and how to get the rest.
- **Throw `McpException`** (or `InvalidOperationException`) with a sentence that says what was wrong and what to do. That text reaches the model. Anything else is reported as a defect.
- **Take a `CancellationToken`**, and an `IProgress<ProgressNotificationValue>` when the work takes more than a few seconds.
- **Stay off the UI thread.** Tool calls arrive on server threads. `StudioMcpHost` and `IdeMcpHost` show how a call is carried to the dispatcher and waited for, and `ShellViewModel.AgentTools.cs` how the shell answers it through its own commands.
- **Confine paths.** Take files relative to the open solution's folder and refuse anything outside it (`ToolInput.FilePathAsync` does both).

`tests/WpfStudio.Mcp.Tests` shows how to test a provider through a real server and real HTTP requests.

## Not built

- **The other direction.** WpfStudio is a server only. The agents in the Agents pane are separate programs that call these tools; WpfStudio itself does not call any MCP server.
- **Standard input/output transport.** The tools act on the running IDE, so the server lives inside it; a client that can only launch a command needs a bridge such as `mcp-remote`.
- **Resources and prompts.** Only tools are offered.
- **OAuth.** A local single-user server uses a static token; the protocol's authorization flow is for remote servers.
- Editing files and changing Git are not offered as tools. Agents already have their own for files and commands; the Git tools only read.
- **Code actions that ask for options** (a dialog, such as Generate constructor with members chosen) or that delete files are refused by `code_apply_action`, as by Ctrl+.
- **Debugging a test** from a tool: an agent asks you to use **Debug** in the Tests pane, or debugs the startup project with `debug_start`.
- **Evaluated values have no members.** `debug_evaluate` returns the value and type the editor's hover shows; members are read through `debug_variables` from the locals.
