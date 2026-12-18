# Language worker and Core measurements on a large solution

A console program, not a test suite. It is not in `WpfStudio.sln`, so CI (`dotnet test WpfStudio.sln`) neither builds nor runs it,
and nothing in it asserts a duration. It writes a synthetic solution, drives the language engine through the requests the editor
sends, and times them.

```
dotnet build tests/WpfStudio.PerfPass/WpfStudio.PerfPass.csproj -c Release -p:EnableWindowsTargeting=true
dotnet tests/WpfStudio.PerfPass/bin/Release/net10.0/WpfStudio.PerfPass.dll generate <empty folder>
dotnet restore <folder>/PerfPass.slnx -p:EnableWindowsTargeting=true
dotnet tests/WpfStudio.PerfPass/bin/Release/net10.0/WpfStudio.PerfPass.dll engine <folder>/PerfPass.slnx <out.json> [repetitions] [blocks]
dotnet tests/WpfStudio.PerfPass/bin/Release/net10.0/WpfStudio.PerfPass.dll core <folder> <out.json> [repetitions]
```

The solution has 40 projects: a core library, 14 class libraries in a chain, 24 WPF libraries with 25 views each (XAML, code-behind
and a view model) and a resource dictionary, and a WPF application. About 3,950 C# files and 627 XAML files, an 8,000-line C# file
and a 1,100-line view. Generate it outside the repository.

`engine` runs a `WorkspaceEngine` in this process, as the worker does, so that allocations can be counted. Blocks: `csharp` (typing
with completion and signature help, diagnostics, Quick Info, colours, CodeLens and outline of the large file), `symbols` (Go to symbol
per keystroke), `refs` (verifying closed files against the disk, Find references, and rename previews of a common
property, a private field and a local variable), `find` (Find in workspace over every file), `typing` (a line typed into a method of the large file, one update per
character) and `xaml` (checking
every project's XAML, again after one file changed, completion, hover, definitions and diagnostics). With none named, all run.
`PERFPASS_PAUSE_SECONDS` makes it wait after the load, for `dotnet-trace collect -p` to attach: a profiler started with the process
also holds up the SDK commands the load starts.

Each operation runs several times; the first is reported apart and the median and worst are of the others. Time depends on what
else the machine runs, allocated bytes (`GC.GetTotalAllocatedBytes`) do not, so both are written. The JSON has every sample and a
digest of each answer, so two builds can be compared for identical answers as well as for time. To compare a change, build this
program against both versions of the source and run them in turns on the same generated solution.

The language latency benchmark in the Workspace tests (`LanguageLatencyBenchmark`, off unless `WPFSTUDIO_BENCH=1`) measures the
same kinds of request through the worker's pipe on this repository's own solution.
