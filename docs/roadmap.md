# Wants and needs: progress and notes

Status for each item on the wants list, ordered roughly by how much it gives for the effort it takes. **Done** items shipped on the `claude/workbench-essentials` branch; **Existing** items were already in WpfStudio before this list.

| Status | Meaning |
| --- | --- |
| ✅ Done | Implemented, with tests |
| 🟢 Existing | Already in WpfStudio; notes cover what is still missing |
| 🟡 Next | Recommended next, with a suggested design |
| 🔵 Later | Larger feature; design notes only |
| 💭 Pipedream | Exploratory; feasibility notes |

## Summary

| Item | Status | Where |
| --- | --- | --- |
| Close Solution | ✅ Done | File > Close solution; `ShellViewModel.Workbench.cs`, `WorkspaceClient.UnloadAsync` |
| Window > Close Tabs | ✅ Done | Window menu: all, other, saved, to the right |
| Help > About | ✅ Done | Help > About WpfStudio, with **Copy version info** |
| Help > What's New | ✅ Done | Help > What's new; entries in `ViewModels/ReleaseNotes.cs` |
| Filterable/searchable Problems | ✅ Done | Problems toolbar: text, severity toggles, scope |
| Filterable/searchable Solution Explorer | ✅ Done | Filter box above the tree |
| Grouped code-behind in Solution Explorer (can be turned off) | ✅ Done | Nesting toggle on the Solution Explorer toolbar; saved in settings |
| Smarter auto-indent for braces | ✅ Done | `Services/CSharpTypingService.cs` |
| Task List | ✅ Done | View > Task List: TODO-style comments plus your own items |
| Pinned File Groups | ✅ Done | File Groups tab beside Solution Explorer |
| Build/Rebuild/Clean solution or project | ✅ Done | Build menu: solution, the project you are in (Ctrl+B), startup project; Solution Explorer: project, Project only, which projects load; `.slnf` files; `ShellViewModel.ProjectScope.cs` |
| Formatting | 🟢 Existing | Code > Format document (C# and XAML) |
| Custom design-time DataContexts | ✅ Done | `d:DataContext` with generated sample data, and preview scenarios (`wpfstudio.preview.json`) |
| Global/scoped tools and tasks (like VS Code) | ✅ Done | View > Tasks; `Core/Tasks`, `Features/Tasks` |
| Debug symbols / extra DLLs / source files | ✅ Done (partial) | Settings > Debugging, Debugger > Modules; Settings > Symbol directories for assemblies the designer cannot find; PDB symbol paths need another adapter |
| Runtime downloader | ✅ Done | Banner on workspace load; `Workspace/Runtimes`, `Features/Runtimes` |
| Moving through code: structure, recent files, problems, marker bar, extend selection, postfix templates | ✅ Done | [README](../README.md), "Type and move around code" |
| Errors across the solution while typing | ✅ Done | Problems; `WorkspaceEngine.ProjectErrors.cs`, `Features/Workbench/ProjectErrorsViewModel.cs` |
| Split designer view | ✅ Done | [README](../README.md), "See the view beside its XAML"; `Features/Designer/XamlSplit*.cs`, `SplitDesignerCoordinator.cs`, `WpfStudio.Core/Documents/SplitViewBook.cs` |
| Template wizards (models from DB/REST/CSV, SQL from model) | 🔵 Later | — |
| Test list with run, debug and run failed | ✅ Done | View > Tests; `Features/Testing`, `WpfStudio.Workspace/Testing`, `WorkspaceEngine.Tests.cs` |
| Extended testing (integration, end-to-end, UI) | 🔵 Later | — |
| Visual Studio extensions (`.vsix`), and an extension API of our own | ✅ Done, but for .NET Framework extensions | Extensions > Manage extensions…; [guide](extensions.md), [state and what is left](vsix-support-plan.md#where-it-stands) |
| Web tunnel, tracing, IDE-scoped debugging, record/replay, smart breakpoints | 💭 Pipedream | — |

## Done

### Close Solution
File > **Close solution** asks about unsaved tabs (Cancel keeps everything open), stops debugging, clears Solution Explorer, Problems, WPF Explorer and the launch choices, then stops the language worker with the new `WorkspaceClient.UnloadAsync`. The settings file forgets the workspace, so the next start opens on the Start page. Opening another solution still closes the current one on its own.

### Window > Close Tabs
**Close all tabs**, **Close other tabs**, **Close saved tabs** (keeps tabs with unsaved edits) and **Close tabs to the right**. Tabs close one at a time; Cancel on a save prompt stops there and keeps that tab and the ones after it. All four are in the command palette.
*Follow-up:* the same commands on the tab's own right-click menu, through AvalonDock's `DocumentContextMenu`.

### Help > About and What's New
About shows the informational version (and commit when the build stamps one), runtime, OS and data folder. **Copy version info** puts them on the clipboard for bug reports. What's New lists `ReleaseNoteCatalog.All`, newest first.
*Follow-ups:* set `<Version>`/`<SourceRevisionId>` in `Directory.Build.props` so About shows a real version; open What's New once automatically when the version changes (store the last version seen in `StudioSettings`).

### Problems filter
A text filter matches code, message, file name and project. Separate terms with spaces; a term starting with `-` excludes matches, so `-CS8618` hides nullable warnings. Toggles show or hide errors, warnings and messages, with counts. The scope list chooses **All files**, **Open files** or **Current file**. The *N of M shown* button clears every filter. The status-bar counts still cover all problems.

### Solution Explorer filter and nesting
Typing in the filter box shows only the files whose name contains the text (or, with a `/`, whose path relative to the project contains it), plus matching package and project dependencies, with every folder expanded. Clearing it restores the tree as it was before filtering.

Nesting follows Visual Studio's rules: `X.xaml.cs` under `X.xaml`, `X.Designer.cs` under `X.resx`/`X.settings`, and dotted partial files under the file they extend (`ShellViewModel.Tools.cs` under `ShellViewModel.cs`, `appsettings.Development.json` under `appsettings.json`). The tree button on the Solution Explorer toolbar turns it off, and the choice is saved.

### Smarter auto-indent
In C# editors:
- Enter between `{` and `}` moves the `}` to its own line, aligned with the opening line, and leaves the caret on an indented line between them.
- Enter after `{` indents the next line by one level; text after the caret moves down with it.
- Enter before a `}` lines that brace up with the line that opened its block.
- Enter after a braceless `if (…)`, `else`, `for`, `foreach`, `while`, `using`, `lock` or `fixed` header indents the body.
- `{` typed on the body line of such a header snaps back to the header's indent. This is the case where you move a brace onto its own line.
- `}` typed on a blank line aligns with the line that opened its block.

None of these apply inside strings (regular, verbatim, interpolated or raw) or comments. Every rule is plain text logic, covered by `CSharpTypingTests`.

### Task List
View > **Task List** has two halves:
- **Comments:** `TODO`, `HACK`, `FIXME`, `UNDONE` and `BUG` in C#, XAML, SQL, PowerShell, JS/TS, CSS, Razor and MSBuild files. Tokens must be upper case and follow a comment opener. `TODO(owner): text` fills the Owner column. HACK, FIXME and BUG sort first. Saving a file updates its rows without rescanning; Refresh rescans everything. Double-click opens the line.
- **My tasks:** your own checklist for the workspace, stored in your profile (`<data>/tasks/<hash>.json`), not in the repository. Start a task with `@` to link it to the caret line of the active file.

### Pinned File Groups
The **File Groups** tab next to Solution Explorer. Pin the open tabs as a group (pin button, or Window > Pin open tabs), add the active file, or right-click a file in Solution Explorer > **Add to file group…**. Each opens a picker that lists the groups, with how many files each has and how many of the files being added it already holds, and names a new group in place; the group used last is chosen to begin with. Double-click a group to open all its files. **Switch to this group** closes the other tabs first. You can rename and delete groups and remove single files. Every group appears in the command palette as *Open file group: …* and *Switch to file group: …*. Groups are personal (`<data>/file-groups/<hash>.json`).
*Follow-ups:* an option to share a group through `.wpfstudio/file-groups.json` in the repository; drag files from Solution Explorer onto a group. A pane added after you last saved a layout docks at the bottom the first time; **Window > Reset to default layout** puts it beside Solution Explorer.

### Tasks, like VS Code
**View > Tasks** reads `.vscode/tasks.json` and `.wpfstudio/tasks.json` in the repository and `<data>/tasks.json` in the profile, merged by label (personal over shared over VS Code). The schema is VS Code's for `shell` and `process` tasks: `command`, `args` (strings or `{ value }`), `options.cwd`/`env`/`shell` at file and task level, `windows` overrides, `group` with `isDefault`, `dependsOn` (labels or `{ label }`) with `dependsOrder`, `isBackground`, `hide`, `detail`, and `problemMatcher`, of which `$msCompile` is understood. Comments and trailing commas are allowed. A task of an extension's type (`npm`, `dotnet`) is reported with its line instead of failing the file. Variables are VS Code's plus `${projectDir}` and `${configuration}`.
- **Running:** each run gets a terminal tab, replaced by the next run once finished. Shell tasks use PowerShell (`-NoLogo -Command`), as VS Code does; `cmd.exe` gets `/d /s /c`. A dependency that is already running is shared, a background task counts as done once started, and a loop is reported. Stop ends the program but keeps its output.
- **Task sessions keep their output flowing without a renderer** (`ConPtyOptions.KeepOutputFlowing`): before, a tab that had never been shown stopped its program once its first screens filled the 64-chunk channel.
- **Problems:** the `$msCompile` matcher reads `file(line,col): error CODE: message` lines from the pseudoconsole's output after stripping escape sequences, and sets `MSBUILDTERMINALLOGGER=off` for the task unless it sets it itself, because the live logger's redraws leave no whole lines.
- **Form editor:** New task, with Test run, saves through the change review by inserting into the file's text, so comments and unknown properties stay.
*Follow-ups:* background problem matchers (`beginsPattern`/`endsPattern`) so a watcher counts as ready only once it reports so; `input` variables (`${input:…}`); editing an existing task in the form; running a task when its file is opened from the Tasks pane's error list.

### Debugger options and modules
netcoredbg 3.2.0-1092 reads `justMyCode`, `enableStepFiltering` and `stopAtEntry` from `launch` (its `attach` reads none), so those three are settings (Settings > Debugging and the Debugger pane), saved in `settings.json`. The Debugger pane's **Modules** tab lists the adapter's `module` events with symbol status and a filter.
*Not possible with this adapter:* symbol search paths, source file maps and "Load symbols from…": it has no `modules` request and no launch option for them, and reads PDBs from beside each assembly. Source Link downloads remain open.

### Runtime check and installer
On every workspace load (and after a project-model refresh) the shell asks the `dotnet` on PATH for `--version` in the workspace folder (which applies `global.json` and its roll-forward exactly as a build does), `--list-runtimes` and `--list-sdks`, and compares with what the executables and test projects target: the base runtime for every `netX.Y` target, the Desktop runtime with a `Microsoft.WindowsDesktop.App` framework reference (or XAML files when the model has no references), the ASP.NET Core runtime with `Microsoft.AspNetCore.App`. A program rolls forward within its major version only. A missing Desktop runtime absorbs a missing base runtime of the same version, because its installer brings it. Legacy .NET Framework projects are checked for their reference assemblies. The answers are kept until an install or **Check again**.
**Install…** reads `releases-index.json` and the channel's `releases.json` from `builds.dotnet.microsoft.com`, takes the newest release with an installer for the machine's architecture on a Microsoft host, asks, downloads it into `<data>/downloads`, checks its SHA-512, and runs it with `/install /passive /norestart` through the shell so it can elevate. An SDK request takes the exact version or the newest of its feature band.
*Follow-ups:* run the check before a build or F5 rather than only on load; offer the developer pack's installer once its download link can be found in a machine-readable list.

## Existing

### Build/Rebuild/Clean solution or project
The Build menu acts on the solution, and right-clicking a solution or project node offers Build, Rebuild, Clean and Restore. **Build *project*** (Ctrl+B) builds the project of the active file, **Build startup project** the startup project, and **Project only** a project without its references. **Settings > Debugging > Before running, build** decides what F5 and Ctrl+F5 build. **Choose projects to load…**, **Unload project** and **Load project** load part of a solution, kept per solution in the profile; `.slnf` solution filters open like solutions and **Save as solution filter…** writes one.
*Follow-ups:* run the tests of a partly loaded solution without the language service through its loaded projects only (today that case tests the whole solution); show a project that only a filter leaves out differently from one the user unloaded.

### Formatting
Code > Format document (Ctrl+Shift+F) formats C# through Roslyn and XAML through the XAML formatter. Format on save, Format selection (Ctrl+K, Ctrl+F) and formatting C# on `;` and `}` follow the repository's `.editorconfig`. Missing:
- **Format on paste**: pasted lines take the indentation of the place they go to and are otherwise left as they were.
- **XAML on `>`**: only C# is formatted while typing.

### Custom design-time DataContexts
The designer draws a view with [design-time data](xaml-preview-scenarios.md#design-time-data): `d:DataContext` with `d:DesignInstance` (sample values generated from the type without running its constructor, or the constructed instance with `IsDesignTimeCreatable`), `CreateList`, `d:DesignData` files, `d:SampleData`, and any markup extension in a `d:` attribute. A view that declares no DataContext gets sample values from the view model its name pairs it with. Preview scenarios let a project define several named DataContexts (`wpfstudio.preview.json` plus a factory method) and switch between them, and **Interact** mode covers live interaction.
A view model matched by name can be written into the view as `d:DataContext` with **Declare**, through the change review.
*Follow-ups:* design-time data in Compiled mode for a view whose code-behind sets no DataContext; `d:DesignData` files with types that have no parameterless constructor; choosing among several view models that match a view equally well.

What is also missing is data contexts that live **outside the project**:
- Add a scenario source in your profile or in `.wpfstudio/preview/` holding `wpfstudio.preview.json` entries that point to a **C# script file** (`.csx`). Compile it with Roslyn against the project's built assembly inside the preview host, so no factory class has to be in the project.
- Or, simpler: a `dataContextJson` scenario that deserializes JSON into the view's DataContext type. This suits read-only layouts.

## Next (recommended order)

The split designer view is the one item left from this list; the next three sections are the original designs of what is now done, kept for reference.

### 1. Global/scoped tools and tasks, like VS Code
This has the highest value of what remains: you would use it every day.
- **Files:** `.wpfstudio/tasks.json` in the repository (shared) and `<data>/tasks.json` (personal), merged; when labels collide, the personal one wins.
- **Schema** (a subset of VS Code's): `label`, `command`, `args`, `cwd` (supports `${workspaceFolder}`, `${file}`, `${projectDir}`), `env`, `group` (`build`/`test`/`none`), `dependsOn` with `dependsOrder: parallel|sequence`, `isBackground`, `problemMatcher: "msbuild"`. The `msbuild` matcher can reuse the build output parser, so errors land in Problems.
- **Running:** each task in its own terminal tab of the existing terminal pane. Parallel `dependsOn` covers "launch client + server".
- **UI:** a Tasks pane listing them with Run/Stop, plus a form editor (label, command, args, cwd, env grid) with **Test run** before saving. Add them to the command palette as `Task: <label>`, and add *Run task…* to the Tools menu.
- Ideally the file reads VS Code's own `tasks.json` too, so existing repositories work immediately.

### 2. Debug symbols, extra DLLs and source files
`DebugSession` always launches netcoredbg with `justMyCode = true`. Steps:
1. Add a **Just My Code** toggle in Settings > Debugging, passed through to `launch`/`attach`. This is a small change and gives the most here.
2. Add **symbol search paths** and **source file maps** (a build path mapped to a local path, for PDBs built elsewhere). Check which launch arguments the pinned netcoredbg release accepts before building the UI; option names differ between debuggers.
3. A **Modules** view (DAP `modules` request) showing which DLLs have symbols loaded, with "Load symbols from…" for a chosen PDB folder.
4. Source Link and decompiled sources: the read-only `GeneratedSources` path already exists, and Go to definition already decompiles into `GeneratedSources/decompiled`. Download Source Link files into it, or open the decompiled type, when a frame has no local source.

### 3. Runtime downloader
- Read the official release metadata (`releases-index.json`, then the channel's `releases.json`) to list versions, download URLs and SHA-512 hashes, so nothing has to be looked up online by hand.
- **Detection:** for each project, map `TargetFramework` (plus `UseWPF`/`UseWindowsForms`, which need `Microsoft.WindowsDesktop.App`) to a required runtime. Compare it with `dotnet --list-runtimes` and with `global.json` against `dotnet --list-sdks`. When something is missing, show a banner on workspace load: *"Shop.App needs .NET 8 Desktop Runtime — Install"*.
- **Install:** copy the debugger installer's pattern (download, verify checksum, install per user), or run the official installer elevated. For .NET Framework targets, detect missing targeting packs and link the developer pack.

### 4. Split designer view (done)
The designer is its own document, so it can already be docked beside the XAML editor by hand. A one-click **Split** would open the XAML editor and designer as a side-by-side pair in one tab: a Grid with a splitter and orientation toggle, kept in sync by the existing selection sync (`IDesignerSourceHost.RevealSelection`/`RevealDesignerSelection`). Remember the split ratio per file.

Done as described, plus stacked orientation, swapped sides, folding either side, **Split every XAML file**, and the splits remembered per workspace. The one designer serves the active split; see the README's "See the view beside its XAML".

## Later

### Template wizards
Build one wizard shell and add each source as a plug-in:
- **Models from a database:** reuse the SQL Server workbench's connection profiles. Read `INFORMATION_SCHEMA.COLUMNS` and the key metadata, map SQL types to C# (nullable-aware), and offer record, class or `ObservableObject` output.
- **From REST:** paste a sample JSON response, or point at an OpenAPI document, and infer types (merge array elements, detect dates, GUIDs and numbers).
- **From CSV/Excel:** header row plus type inference over the first N rows.
- **SQL from a model class:** use the Roslyn semantic model of the class under the caret to generate `CREATE TABLE` (keys from `[Key]` or `Id`, lengths from `[MaxLength]`) and, optionally, CRUD procedures.
- Send all output through the existing **preview changes** dialog, so nothing is written unreviewed.

### Extended testing
1. **Test Explorer:** done, as View > Tests. The language worker finds the tests by their attributes, `dotnet test` runs them and its TRX files say what happened. Microsoft.Testing.Platform projects (MSTest and NUnit runners, xUnit.net v3 with its platform runner) now run as their own application, and one case of a parameterized test runs or debugs on its own. Still open: running tests by themselves after an edit, coverage and live progress for Microsoft.Testing.Platform projects, and xUnit.net v3 projects on their native runner. Code coverage is done too: a run with coverage, a summary in the Tests pane and a margin in the editor.
2. **Integration tests:** mostly organization. Filter by trait or category (done), per-run environment settings such as connection strings (done, as the Tests pane's **Run setup**), and a "start dependencies" step, which the Tasks feature above can provide.
3. **UI / end-to-end:** WPF has no true headless mode, but **FlaUI** (UI Automation) drives a real window in tests and works on CI agents with a desktop session. A **Record test** mode could emit FlaUI code from the inspection agent's view of clicks and typing; it shares its plumbing with *record and replay* below.

## Pipedreams: feasibility

- **Web tunnel to launch in a browser:** a WPF window cannot render in a browser. The realistic version tunnels the app's backend services (Microsoft Dev Tunnels CLI) so a phone or teammate can reach them. For the UI itself, the closest option is remote streaming, which is a different product.
- **dotTrace-like tracing:** built for modern .NET as the [performance profiler](performance-profiler.md): EventPipe through `Microsoft.Diagnostics.NETCore.Client` with the sample profiler, and `TraceEvent` to build call trees, a flame graph, a thread timeline and findings. Its tools are also offered to coding agents through the [MCP server](mcp.md). .NET Framework and native frames still need ETW.
- **IDE-scoped context debugging:** the intent needs clarifying: debugging WpfStudio's own extensions, or scoping debugging to the active feature? A file group could define "my code" for Just My Code.
- **Record and replay debug sessions:** the inspection agent (startup hook) already sits in the target process. Start with **input recording** (routed input plus UIA element paths) and replay through UIA, together with VM property snapshots at each step. Full state replay (time-travel) is far harder and out of reach without a TTD-style engine.
- **Smart breakpoints:** the most achievable pipedream, because conditions, hit counts and tracepoints already go through DAP. Design:
  1. On a hit, the IDE reads the frame's locals and arguments through DAP `scopes`/`variables`, to a chosen depth, as a JSON snapshot.
  2. The user's snippet runs **in the IDE** with Roslyn scripting, against the snapshot as typed globals (`value.Snapshot?.Branch` works on the snapshot). Helpers: `Log(...)`, `Save(name, obj)`, `Capture()` (the whole frame), `Count(key)`.
  3. A *Stop* / *Continue* choice per breakpoint. Output collects in a "Breakpoint log" pane and is written to a file when the session ends or pauses.

  The limit: the snippet sees copies, not live objects, so it cannot call methods on them. netcoredbg's evaluator handles simple expressions only, with no lambdas or LINQ. For live calls, keep the expression part small and send it through DAP `evaluate`.
