# Performance profiler

Open **Tools > Performance profiler…**, or find **Performance profiler** in the command palette. The workbench records a running .NET application, on modern .NET or on [.NET Framework](#net-framework), or starts one under the profiler, and shows where its time went: a thread timeline, a flame graph, a call tree, hot spots, every garbage collection, exception, lock wait and activity with its stack, and a comparison of two recordings. It works without a loaded solution.

It is the execution-time counterpart of the [memory profiler](memory-profiler.md), and the fourth stage of the [profiling suite](profiling-suite-design.md). It is a different thing from [performance tracing](performance-tracing.md), which is WpfStudio measuring itself.

**Status: built on 2026-12-15 in a Linux container, then run on Windows by CI.** Recording, analysis and the worker are tested against a real .NET process, on Linux and on `windows-latest`, where the shell smoke test also records through the workbench in the real window. Nobody has used the workbench by hand yet, and attaching to a WPF application is untested. The pictures below were drawn by WPF under Wine from recordings of the test fixture. See [VALIDATION.md](../VALIDATION.md#performance-profiler-and-mcp-server-2026-12-15). Recording .NET Framework was added afterwards and has run on CI's Windows machine only, against a console program on .NET Framework 4.8: see [its entry](../VALIDATION.md#performance-profiler-for-net-framework-2026-12-15).

![The overview of a recording: the thread timeline, headline numbers, what the threads were doing and the findings](images/performance/overview.png)

## Record

1. Pick a process in the toolbar. The list holds the running .NET processes of your account, and refreshes when you open it: those on modern .NET that accept a diagnostics connection, and those on .NET Framework, which are marked as such and [need WpfStudio to run as administrator](#net-framework).
2. Press **Record**, then use the application the way that feels slow.
3. Press **Stop and analyze**. **Discard** stops and deletes what was recorded.

While it records, the strip under the toolbar shows the elapsed time, the size of the trace so far and, once a second, the process's CPU use, managed heap, pool threads, exceptions and lock contention. The process is never paused, and it keeps running when the recording stops. Several processes can be recorded at once.

**Start a program** records from the first instruction, which is the only way to see startup. It lists the programs the open solution builds and takes any `.exe`, or a `.dll` that runs with `dotnet`.

**Open trace…** reads a `.nettrace` file or, on Windows, an `.etl` file: one recorded here, by `dotnet-trace collect`, by PerfView, or by an agent through the [MCP server](mcp.md). Up to eight traces stay open; the selector at the right of the view bar switches between them, and closing one leaves its file on disk. A recording stopped while eight are open is saved all the same: the workbench names its file, and it opens once another is closed.

Recordings are written to `traces` in WpfStudio's data folder (`%LOCALAPPDATA%\WpfStudio\traces`). They are standard files: `.nettrace` for modern .NET, which PerfView and Visual Studio also open, and `.etl` for .NET Framework, which PerfView and Windows Performance Analyzer open. The export button writes a copy of the shown recording anywhere you choose, or its sampled stacks as a [speedscope](https://www.speedscope.app) file.

### What a recording collects

| Always | What it gives |
| --- | --- |
| The stack of every managed thread, about once a millisecond | Time per method, per call path and per thread, and what each thread was doing |
| Garbage collections | Each collection's generation, reason and pause |
| Exceptions | Type, message and the stack that threw |
| Lock contention | How long each wait for a contended lock lasted, and where |
| JIT compilation and thread pool changes | Methods compiled and how long that took; the pool running out of free workers |
| Runtime counters, once a second | CPU, managed heap, pool threads, exceptions and lock contention in the strip while it records. They are kept in the trace; the workbench does not chart them yet |

The options button (the sliders at the right of the toolbar) adds:

- **Allocations**, on by default: the runtime's allocation samples, about one per 100 KB allocated, each with the stack that allocated. They feed the *Allocations* metric and the allocation rate finding. They are samples: the totals are estimates, and a type that is allocated rarely in small amounts may not appear.
- **Activities (spans)**, on by default: the start and duration of every `System.Diagnostics.Activity`, which is how HTTP requests, database commands and an application's own operations show up with exact times. **This changes what the application does while it is recorded:** it creates activities it would otherwise skip, so `HttpClient` adds a `traceparent` header to outgoing requests. Turn it off where that matters.
- **More providers**: a checklist of well-known providers (logging, HTTP, DNS, sockets, TLS, both SQL clients, ASP.NET Core hosting), each with a level, over a text box of `EventSource` names in `dotnet-trace` syntax, `Name[:Keywords[:Level]]`, separated by commas. Checking a provider adds it to the text, and the text can name any other provider. Their events appear as *Custom events*; a Start/Stop pair becomes one event with a duration.

Modern .NET is recorded through the runtime's diagnostics connection, which arrived with .NET Core 3.0; the tests run against .NET 10. A process started with `DOTNET_EnableDiagnostics=0` does not appear in the list. .NET Framework has no such connection and is recorded by Windows instead.

## .NET Framework

A process on .NET Framework 4 or later is recorded with Windows event tracing (ETW). The workbench, the views, the findings and the agent tools are the same, and a program of a .NET Framework project is offered under **Start a program** like any other. What differs:

- **WpfStudio has to run as administrator.** Windows allows only administrators to sample the processors. Without that, a .NET Framework process is still listed, marked *run WpfStudio as administrator to record*, and a recording that is started anyway is refused with that reason. Close WpfStudio and start it with **Run as administrator**. A program started from the workbench then runs as administrator too.
- **The recording is an `.etl` file.** It is one file, with the runtime's list of its methods merged in, and reads the same in PerfView. An `.etl` file that PerfView recorded with the .NET runtime's events opens here as well; when it holds several .NET processes, the busiest is shown. Reading `.etl` files works on Windows only.
- **Time on and off a processor is measured.** Windows samples every processor each millisecond and logs every context switch. *Running* and *Native code* are then the time a thread had a processor, in managed or in native code, and every wait lasts exactly as long as the thread was off the processor. What a wait was for still comes from the frames it was in.
- **Native code is in the stacks, by module.** A frame reads `[native code in clr.dll]`: no symbol files are read, so the module is all there is to say. A wait is shown in the managed method that waits, not in the runtime and the kernel under it. Threads that never run managed code appear too, as *Native thread*.
- **A wait for a lock is partly recognized by where the thread waits.** The desktop runtime enters a lock in native code the compiler calls directly, with no managed frame to say so, and it reports a wait only for a lock that was waited for before: on the build machine the first wait for the fixture's lock had no event, and the two that followed had one. So a method that blocks inside the runtime without calling a wait method is taken to be entering a lock, and gets a lock-wait event with the measured duration; the event says that it was recognized this way. `Thread.Join` blocks the same way, and is told apart by who woke the thread: Windows logs every wake, and a thread woken by one that was ending had waited for that thread, not for a lock. A recording another tool made without those events shows such a wait as a lock. Waiting for one of the runtime's own locks does look the same, as when another thread is running a static constructor this thread needs. A wait that began while the runtime had the threads suspended, for a garbage collection, is not taken for a lock.
- **Activities** are recorded when the application uses the `System.Diagnostics.DiagnosticSource` package, which is where `ActivitySource` lives on .NET Framework. They keep their parents whichever ids they carry. Unless a program asks for W3C ids, .NET Framework gives an activity an id of the older kind, a text that grows with each level, and both kinds can occur in one program. A span is linked to its parent by whichever the two have.
- **The strip while recording** shows the process's CPU use and working set as Windows reports them. The desktop runtime does not publish the counters modern .NET does.
- **Files are large and stopping takes a while.** While it records, Windows samples every process on the machine, not only the one you chose. On the build machine a recording of about two seconds was 18 to 37 MB, and stopping one of a running process took about nine seconds: the runtime is asked to list its methods, and the two parts are merged.

What it cannot show: a wait that had not ended when the recording stopped is not counted, so a thread that stayed blocked the whole time does not appear (Windows reports where a thread waited when it runs again). Native functions have no names. .NET Framework 2.0 to 3.5 is not offered.

## The timeline

The timeline stays above every view. Each lane is a thread, coloured by what it was doing in each slice of time: **Running** managed code, **Native code**, waiting for a **Lock**, **Blocked on a task**, in synchronous **I/O**, in **Sleep**, or **Waiting** on a handle. Idle stretches are dim. Above the lanes are the CPU the process used, and marks for garbage collections, exceptions, lock waits and spans; hover one to read it, click it to open it in Events.

![The timeline zoomed to a selected stretch of one thread, with chips naming the selection](images/performance/timeline-range.png)

- **Drag** across the timeline to select a stretch of time. The flame graph, the call tree, hot spots and Events then count only that stretch, and a chip under the timeline says so. Click the timeline, press **Escape**, or close the chip to clear it. The overview always describes the whole recording.
- **Click a thread's name** to follow that thread alone; click it again for all threads.
- **Ctrl+wheel** zooms around the pointer, **Shift+wheel** moves sideways, and the zoom button fits the selected range. The lanes are drawn again from the samples at each zoom level, so a short stall does not disappear in a wide view.

In a recording of modern .NET only *Running* is measured: the runtime reports the thread inside managed code. The other states are inferred from the innermost frames of a sample taken outside managed code, so a thread shown in native code may be working or blocked in a call this build does not recognize. A recording of [.NET Framework](#net-framework) measures both the time on a processor and every wait.

A UI thread's waits are carried out by its dispatcher: the runtime calls the dispatcher's synchronization context to do the waiting, so that the window is not re-entered meanwhile. Those frames are read through, in recordings of both runtimes, so a UI thread blocked on a task or on a lock is shown as that.

## Overview: findings first

The overview is where to start. It shows the duration, CPU time, blocked time, GC pauses, bytes allocated, lock waits and exceptions; one bar of what all the threads were doing; the modules the time was in; the heaviest call path; and the **findings**.

| Finding | What it points out |
| --- | --- |
| The UI thread was busy | Stretches of 150 ms or more in which a UI thread did not return to its message loop, so input and rendering waited |
| Threads blocked waiting for tasks | `Wait`, `Result` or `GetAwaiter().GetResult()` holding a thread while the task ran elsewhere, by the method of yours that did it |
| Threads waited for locks | Contended lock acquisitions, grouped by where they waited |
| Garbage collection paused the process | Pauses above 3% of the recording, or one of 50 ms or more |
| The thread pool ran out of free workers | The runtime adding threads because queued work was waiting |
| Exceptions were thrown | 20 or more, grouped by type |
| Compiling methods took time | JIT time of 200 ms or more that is also 5% or more of the recording |
| Allocation rate | 50 MB per second or more, with the types allocated most |
| One method dominates | A method whose own code is 20% or more of the active time |
| This trace is incomplete | Lost events, or a process that ended before the runtime described its methods |

Each finding says what was seen, why it matters and what to do about it, and lists its evidence. Click a row of evidence to go there: the time range is selected, the thread followed, and the method or event opened. A finding is evidence to check, not a verdict.

## Where the time went

The flame graph, the call tree and hot spots are three views of the same stacks, and share one filter bar:

- **What is counted**: *Time*, *Allocations* (bytes, by the code that allocated), *Lock waits* (time spent waiting for contended locks) or *Exceptions* (by the code that threw).
- **Which time**: *CPU* is managed code running. *Active*, the default, adds native calls. *Blocked* is locks, sleeps, I/O, waits and blocking on tasks. *Wall clock* is all of it, without idling.
- **My code**, on by default, folds framework and runtime frames into the method of yours that called them. A method's own time then includes the framework work it caused, which is usually the question. Turn it off to see inside the framework. Framework code is recognized by where its module lives and by its name; packages your application ships count as yours.
- The time range and the thread chosen in the timeline.

![The flame graph with one method selected, and the method inspector beside it](images/performance/flame-graph.png)

**Flame graph (Ctrl+2).** Every call path at once: callers on top, and a box's width is its share of the total. Frames of your code take a strong colour by their type, so the methods of one class look alike; framework frames are washed out by module. Click a box to inspect the method, and every other box of that method is outlined. Double-click, or **Enter**, zooms into a subtree; the breadcrumb goes back. The arrow keys move between boxes. Type in the search box to highlight methods or modules by name.

![The same flame graph in the Light theme](images/performance/flame-graph-light.png)

**Call tree (Ctrl+3).** The same paths as a tree, from the thread starts down, with total and own time and share on every row. The heaviest path is opened for you when the tree loads. Expanding a row asks the worker for its children; the tree is never loaded whole.

![The call tree, limited to the application's own code](images/performance/call-tree.png)

**Hot spots (Ctrl+4).** Methods by their own time, wherever they were called from, or by total time. Filter by method or module name.

![Hot spots with the inspector showing who calls the selected method](images/performance/hot-spots.png)

**The method inspector** follows the selection in all three views: the method's own and total time, who called it and what it called with each one's share, and the threads it ran on. Click a caller or callee to walk the graph. **Go to source** opens the method's declaration when the open solution declares it. The inspector button in the view bar hides it.

Async methods read as written: `Shop.Orders+<LoadAsync>d__4.MoveNext()` is shown as `Shop.Orders.LoadAsync() [async]`, lambdas and local functions are named after the method that holds them, and generic types read as C# writes them (`Dictionary<ulong, T>`).

## Events

**Events (Ctrl+5)** lists everything that has an exact time: spans, garbage collections, exceptions, lock waits, UI freezes, JIT compilation, allocation samples, thread pool changes and custom events. Choose a kind, search by text, and sort in order, longest first or largest first. The time range and thread from the timeline apply here too.

![Events grouped by title, with the count, total, average, 95th percentile and worst of each](images/performance/events.png)

**Group** folds events with the same title into one row with its count, total, average, 95th percentile and worst: every span of one name, every exception of one type, every lock taken at one place. Select an event for its details: its properties (a span's tags, the reason of a collection, the owner of a lock) and its stack, whose frames open in the method inspector. **Look at this moment** limits the other views to the time the event took, to see what ran during it.

## Compare two recordings

**Compare (Ctrl+6)** matches the methods of the shown trace with those of another open trace by name and module, and lists what changed most: own time before and after, the difference as a bar (slower to the right in red, faster to the left in green), and methods that are new or gone. Record the same scenario before and after a change, open both, and pick the earlier one as the baseline. A comparison is always of whole recordings, in the metric and kind of time chosen in the filter bar.

![A comparison of two recordings of the same program](images/performance/compare.png)

## Reading the numbers

- Time is **sampled**. A method that ran for less than the sampling interval may not appear, and a few milliseconds either way are noise. More samples make a better estimate; a figure built from a handful of samples is a hint.
- Events carry **exact** durations: a collection's pause, a lock wait and a span are measured by the runtime or the application, not sampled.
- In a recording of modern .NET, only threads that run managed code are sampled, and only their managed frames: native code shows as time in the managed method that called it. A recording of .NET Framework has every thread and its native frames, by module.
- An async method appears under the thread that ran each part of it, not under the method that awaited it. Time awaiting is not in the stack views at all; a span around the operation measures it.
- When the recording buffer (256 MB) fills faster than it is emptied, events are lost. The trace then says how many, and its totals are lower bounds. Record for a shorter time or turn off **Allocations**.
- A process that is closed before the recording stops may leave methods without names, because the runtime describes them at the end. Stop the recording first.

Every trace lists what it cannot show at the foot of its overview, and an incomplete trace says so in a banner above every view.

## Agents

With the [MCP server](mcp.md) turned on, a coding agent can do all of this through tools: list processes, record, read the findings, the hot spots and the call tree, and bring a view in front of you with `studio_show_trace`. The workbench and the tools share one profiler, so a recording an agent starts appears here while it runs, and a trace you recorded is there for the agent to read.

## How it is built

```mermaid
flowchart LR
  UI[Performance workbench] --> VM[View model: one bounded question per view]
  Tools[MCP tools] --> Client
  VM --> Client[Shared trace profiler client]
  Client -->|JSON-RPC over a current-user pipe| Worker[Profiling worker]
  Worker -->|EventPipe| Target[A process on modern .NET]
  Worker -->|Windows event tracing| Desktop[A process on .NET Framework]
  Worker --> File[.nettrace or .etl file]
  File --> Model[Samples, stacks and events in memory]
  Model --> Analysis[Call trees, hot spots, timelines, findings]
```

`WpfStudio.Contracts` defines the requests and results. `WpfStudio.Profiling` records modern .NET through `Microsoft.Diagnostics.NETCore.Client` and .NET Framework through an event tracing session of `Microsoft.Diagnostics.Tracing.TraceEvent`, the library that also reads both kinds of file into one model. It has no WPF dependency, so its tests run on any platform; recording and reading `.etl` files need Windows. `WpfStudio.ProfilingHost`, the worker that already hosts the memory profiler, holds the traces outside the IDE. The IDE asks bounded questions (one level of a tree, one page of events, 800 slices of a timeline) and never loads a trace into its own process.

A recording is read whole when it stops: opening a trace has a twenty-minute deadline, a question two minutes. If the worker is lost, the open traces close and the workbench says so; the files stay on disk and can be opened again.

Not built: native processes, names for native functions (which need symbol files), async causality (which method awaited which), per-line timing, and instrumentation that counts calls. The [profiling suite design](profiling-suite-design.md) keeps these in its later stages.

## Validation

`WpfStudio.Profiling.Tests` records `WpfStudio.TraceWorkload`, a fixture program that burns CPU in a known method, recurses, blocks on a task, contends a lock, sleeps, throws, allocates and emits spans, and checks that each shows up where it should: the hot method and its callers, the states of the main thread, the findings, exact event durations, allocation stacks, the comparison of two runs and the speedscope export. It also covers the model on hand-built samples, frame naming, and the worker and its client end to end.

On Windows, as an administrator, the same suite records the fixture built for .NET Framework 4.8 with Windows event tracing, running and started under the profiler, and checks it against the same shape, with what only Windows measures added: the time of each wait, native modules in the stacks, waits read through a synchronization context, a wait for a thread to end that is no lock, and spans that have no W3C ids. `WpfStudio.Mcp.Tests` records it through the agent tools. These cases return at once when the test process is not an administrator, so they run on CI and from an elevated prompt, and nowhere else.

`WpfStudio.App.Tests`, the shell smoke test, records the same fixture through the workbench in the real window with the real worker, and opens the overview, hot spots, the flame graph, the call tree and the events.

`WpfStudio.Shell.Tests` covers the workbench's view model against a scripted profiler: what is asked for and when, how the filters reach every view, the method inspector, findings as navigation, recordings started by an agent, comparison and export.
