# StartupBench

Replays what the IDE does when a solution opens — load, open tabs, analyze them, scan the project's XAML, and after a
cached start the background refresh — through the real `WorkspaceClient` and language worker, then prints when each step
finished and the worker's own timing report. Use it to measure startup on a solution you cannot share: the output is
timings and counts, not source.

```
dotnet build src/WpfStudio.WorkspaceHost -c Release
dotnet run -c Release --project tools/StartupBench -- --solution path/to/Your.sln ^
    --host src/WpfStudio.WorkspaceHost/bin/Release/net10.0/WpfStudio.WorkspaceHost.exe --label before --out before.json
```

- The first run on a solution is a full MSBuild load; later runs start from the saved project model, as the IDE does, and
  then refresh it in the background. The first lines say which happened. Set `WPFSTUDIO_WORKSPACE_CACHE` to an empty
  folder to measure a full load again.
- `--tabs N` opens N editors (a third XAML pages, a third their code-behind, the rest other C# files). `--no-refresh`
  stops after startup.
- Before sharing the output, read the `note:` lines and the status messages at the top: they can name projects or files.
