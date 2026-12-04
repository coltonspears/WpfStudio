# StartupBench

Replays what the IDE does when a solution opens — load, open tabs, analyze them, scan the project's XAML, and after a
cached start the background refresh — through the real `WorkspaceClient` and language worker, then prints when each step
finished and the worker's own timing report. Use it to measure startup on a solution you cannot share: the output is
timings, counts and compiler error codes, not source.

From the repository root, in PowerShell:

```powershell
# The worker as tools/Publish.ps1 ships it: ReadyToRun, so Roslyn is not compiled again on every start.
# A plain `dotnet build` of the worker works too, but its first compilations include that JIT time.
dotnet publish src\WpfStudio.WorkspaceHost -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true -o artifacts\bench-worker
dotnet build tools\StartupBench -c Release

$worker = "artifacts\bench-worker\WpfStudio.WorkspaceHost.dll"
dotnet tools\StartupBench\bin\Release\net10.0\StartupBench.dll --solution "C:\path\to\Your.sln" --host $worker --label run1 --out run1.json
```

- The bench shares the IDE's saved project models, so it starts the way the IDE would: from the saved model when there is
  one, then refreshing it with MSBuild in the background. The first line says which happened. To measure a full MSBuild
  load, give it an empty folder for that run:

  ```powershell
  $env:WPFSTUDIO_WORKSPACE_CACHE = "$env:TEMP\bench-cache-empty"; Remove-Item -Recurse -Force $env:WPFSTUDIO_WORKSPACE_CACHE -ErrorAction SilentlyContinue
  # ...run the bench...
  Remove-Item Env:WPFSTUDIO_WORKSPACE_CACHE
  ```

- `--tabs N` opens N editors (a third XAML pages, a third their code-behind, the rest other C# files; all C# when the
  solution has no XAML). `--no-refresh` stops after startup. `--out file.json` saves every step and both timing reports.
- `errors in open C#` lists the compiler error codes found in the open files, per pass. Errors the IDE reports but Visual
  Studio does not point at a project model the worker loaded differently, which is worth reporting with those codes.
- It measures the language worker and its client, not the IDE window: the shell's own startup is not in these numbers.
- Before sharing the output, read the `note:` lines and the status messages at the top: they can name projects or files.
