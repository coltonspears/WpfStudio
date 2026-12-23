# StartupBench

Replays what the IDE asks of the language worker when a solution opens, through the real `WorkspaceClient` and worker, and
prints when each step finished: the load, the open tabs' diagnostics and reference counts, the project's XAML scan, and the
MSBuild refresh when the start needs one. The tabs react to the client's events as the IDE's editors do, so a change that makes
them analyze again shows in the numbers. Use it to compare two builds of the worker, or to measure a solution you cannot share.

From the repository root, in PowerShell:

```powershell
# The worker as tools/Publish.ps1 ships it: ReadyToRun, so Roslyn is not compiled again on every start.
dotnet publish src\WpfStudio.WorkspaceHost -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -o artifacts\bench-worker
dotnet build tools\StartupBench -c Release

# A folder of its own for the saved project models, so that the IDE's are left alone. The path must be a full one.
$env:WPFSTUDIO_WORKSPACE_CACHE = "$PWD\artifacts\bench-models"
$worker = "artifacts\bench-worker\WpfStudio.WorkspaceHost.dll"
dotnet tools\StartupBench\bin\Release\net10.0\StartupBench.dll --solution "C:\path\to\Your.sln" --host $worker --label run1 --out run1.json
```

Restore the solution first. The first line of the output says which kind of start was measured:

- **Full MSBuild load**: the folder has no model of this solution yet.
- **Saved model, unchanged**: every start after that, as long as no project file changed. MSBuild does not run.
- **Saved model, refreshed by MSBuild**: a project changed since, or another build of the worker saved the model. Run it twice
  after building the worker, and count the second.

| Option | Meaning |
| --- | --- |
| `--tabs 8` | How many files to open: a third XAML pages with their code-behind, the rest other C# files, spread over the solution |
| `--later 20` | Opens one more C# file after that many seconds, from a project no other tab is in |
| `--no-refresh` | Leaves out the MSBuild refresh of a saved model |
| `--processors FFF` | Keeps the bench and the worker on these processors, a hexadecimal mask |
| `--reports` | Prints the client's and the worker's own timing reports too |
| `--out run1.json` | Saves the numbers, every step and both reports |

To compare two workers on a computer that is doing other things as well, run both at once on separate halves of the
processors (`--processors FFF` and `--processors FFF000` for 24), each with a folder of its own for the models, then once more
with the halves swapped. One run after the other mostly measures what else the computer was doing.

The output:

- All times are milliseconds since the load was asked for. *All tabs* is when each tab has shown diagnostics once, *settled* when
  the last analysis of any tab ended, and *quiet* when nothing had been running for 2.5 seconds.
- *Longest wait for another request's turn* is how long an edit, a close or the scan waited for another one to finish first.
- The error codes are what the compiler reports in the open C# files. Errors that Visual Studio does not show point at a
  project the worker loaded differently.
- It measures the worker and its client, not the window: what the IDE does before and after is not in these numbers.
- Before you share the output, read its first lines and the `note:` lines: they can name projects or files. The rest is timings,
  counts and compiler error codes.
