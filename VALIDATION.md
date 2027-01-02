# Validation record

Validation was performed on this Windows 11 x64 workstation on 2026-09-26–28. The machine has a Ryzen 9 5900X, approximately 96 GiB of RAM, .NET SDKs 9 and 10, Desktop runtimes 8–10, WebView2, and SQL Server LocalDB. An isolated SDK 8.0.425 installation was also used for compatibility verification without changing the system toolchain. Full Visual Studio is installed on this workstation; this is not a clean-machine certification.

## Visual Studio extensions (2027-01-01)

What is built and what isn't is in [the plan](docs/vsix-support-plan.md#where-it-stands), and what you can do with it in [docs/extensions.md](docs/extensions.md). This entry says what was tried.

**Twelve real extensions.** `SsmsResultsGrid` and eleven from the Open VSIX Gallery, run as they are in a separate copy of the IDE with its own settings. [The guide lists each result](docs/extensions.md#extensions-that-were-tried).

- **Seen doing their main job:** SsmsResultsGrid, Blue Steel Theme Pack (three of its eight themes looked at), CodeShot, CsProjFormatter, Max Line Length, Rainbow Braces, Image Preview (PNG and SVG), File Explorer, VSIX Tree Viewer, VSClock, F# Interactive.
- **Not seen to the end:** Copy Branch Name shows its command and starts, but wasn't run, because it would have overwritten the clipboard.
- **All but SsmsResultsGrid together:** eleven in one window start without an error.

**Solution Explorer.** In the running IDE, with File Explorer and VSIX Tree Viewer: opening and closing entries, a double click, Enter, the menus and the search. Delete leaves an extension's entries alone. Dragging and the preview on a single click are covered by tests only: `EntryDraggingTests` for the tree, and `ExplorerEntriesTests` for what reaches the extension. Nothing was dragged with a real mouse.

**The gallery.** The list, the search, the details and the licence text of [the Open VSIX Gallery](https://www.vsixgallery.com) were read from the live site. A package was downloaded and checked from the page, up to the question about its licence. Blue Steel was installed from the page to the end, and its themes switched in the settings and the command palette. The page with the members of a pack was tried with a pack made by hand.

**Themes, the sample, safe mode.** Tried in the running IDE: a theme from a package is offered and applied, `samples/TodoExtension` installs and opens its pane, and a start in safe mode loads none of it.

**Typing.** One typed character in a C# file, middle of the run, in milliseconds:

| | |
| --- | --- |
| No extensions | 0.42 to 0.62 |
| The editor parts are loaded and none takes part | 0.64 to 1.16 |
| Nine sample parts that color, draw and check | 2.6 to 3.5 |
| Colored C#, no extensions | 0.65 to 0.79 |
| Colored C#, none takes part | 0.95 to 1.05 |
| Colored C#, and an extension asks after each character what kind of word stands where | 0.93 to 0.97 |

**Packages for authors.** `WpfStudio.Extensibility` and `WpfStudio.Bridge` were packed, and a new project that knows nothing but the package builds a `.vsix` that the report calls good. Neither is on nuget.org.

**Tests.** 14,124 tests in fourteen projects, 754 of them for extensions, 157 of them with the real window. One is skipped, because it needs the .NET SDK 8. All others pass. The first full run had three failures:

- **One was a fault, now fixed.** An extension's picture of a module led to an icon that WpfStudio doesn't have. `ExtensionIconTests` found it.
- **Two came from the load of several suites at once.** One waits for the background worker, the other for the compiler. They passed alone, three and five times in a row, and then in their whole suites.

After the first review of the pull request, the Shell, Extensions and App suites ran again in full, and a Release build. The other projects didn't change and weren't run again. The review and that run led to these changes, each with tests that fail without it:

- **Changes for an earlier text are dropped.** Formatting, renaming and a language server's own edits are no longer made in a text that was typed in meanwhile (`WorkspaceEditTests`, `OtherLanguageTests`).
- **Lists of extensions can be refreshed while they load.** The cancelled first run came out as an unexpected error, and in a test it ended the whole process (`GalleryPageTests`, `GalleryViewModelTests`). A pane that is shown again while it opens is made once (`ExtensionPaneTests`).
- **One test outside this work failed once.** `DocumentPreviewTests.ATableSaysWhatIsWrongWithIt` reads a text that another thread sets just after the table it waits for. In the IDE both are set on the same thread.

**The release.** `tools/Publish.ps1` ran to its end in a copy of the repository, without its tests and without downloading anything. The published program passes `tools/Smoke-Portable.ps1`. With the eleven extensions it starts them all, and shows File Explorer's folder, the colored braces, the clock, CodeShot's pane and a running F# session.

**Two windows at once.** They share one list of installed extensions. A change in one window keeps what the other installed, and a second window that opens while the first is still starting its extensions doesn't take that for a crash. Both have tests (`ExtensionStoreTests`, `StartRecordTests`, `ExtensionSessionTests`).

Not validated:

- Any extension beyond the twelve, and the parts of them that the guide doesn't mention.
- In the running IDE: CodeLens rows and colors from a grammar that an extension brings, and turning an extension off after it crashed. Tests cover them.
- The release with the .NET runtime included (`-SelfContained`), and the release workflow on GitHub.
- The names and numbers listed as not confirmed in `src/WpfStudio.VisualStudio.Compat/SOURCES.md`.

## Submenus, overlays over terminals, dialogs and agent conversations (2026-12-30)

**Submenus.** The report came from another PC, where a menu often closed while the mouse was on its way to its submenu; it does not happen on this one. With Windows' menu delay (`MenuShowDelay`) set to 0 inside the test process, the old code closed the submenu within 30 ms of the pointer leaving its entry; with the default of 400 ms it stayed open. With `SubmenuHover` it stays open in both. The other PC's setting has not been read, so this is the likely cause and not a confirmed one.

**Terminals under overlays.** A terminal is a browser window of its own, which Windows draws over WPF. While an overlay is open, `OverlayCover` tells the terminals and each shows a still picture of itself instead. Tried in the running IDE at 1080 × 800 with an agent session running: Settings and Go to file are drawn over the terminal whole, and it takes input again once they close.

**Dialogs.** Questions, prompts and errors are drawn by WpfStudio (`Features/Dialogs`). Two native message boxes stay on purpose: a failure before the theme is loaded, and the updater, which runs without the main window.

**Conversations.** Reading the real histories on this workstation, counts only:

| | First time | Again |
| --- | --- | --- |
| This repository, 15 conversations | 83 ms | 6 ms |
| Every folder, 534 conversations | 4 s | 19 ms |

Reading one conversation took at most 81 ms. Of the 111 conversations of Codex 6 could be read: it compresses the older ones, which can still be resumed. Of the 252 of Cursor 27 can be resumed in a terminal; the others were held in its window.

Tried in the running IDE with a stand-in program that keeps its conversations as Claude Code does: a tab takes its conversation's title, comes back with its solution after a restart, and is resumed in place with `--resume`; the history lists, reads and continues the conversation in a new session, whose prompt is typed and not submitted; switching solutions in one window keeps the ended tab and brings back the other solution's; both menus open with the menu key.

Not validated: resuming in the real Claude Code, Codex, Cursor, GitHub Copilot and opencode from WpfStudio. Their options were read from `--help` (Claude Code, Codex, Cursor), a changelog (GitHub Copilot) and source code (opencode). The submenus were not tried with a real mouse in the running IDE, only with a scripted pointer in tests. The display was asleep, so the pictures of the running IDE were drawn in software.

## From an edit to the new picture in the designer (2026-12-24)

Every pause in typing drew the whole view again. What took the time, by stage, for one edit of `MainWindow` (9,015 elements, 1480 × 940) in the preview process:

| Stage | Before, ms | What was found |
| --- | --- | --- |
| Drawing the picture | 1,667 | 36 drop shadows with a blur of 40, drawn in software. Half the size takes a fifth of the time |
| Collecting the outline | 807 | For each element WPF was asked the way up to the root, and measured everything inside every ancestor with a shadow each time |
| Creating the elements and laying them out | 800 | About 250 of it went into writing 1,964 binding messages to a debugger that was not there |
| Reading the markup, binding failures, the rest | 340 | |
| Outside the preview process | about 400 | 3.4 MB of JSON for the outline |

What changed:

- An edit that only moves text, such as a line break, an indentation or a comment, keeps the view (`PreviewEngine.Reuse`). The outline, selection, source navigation, binding and resource origins and the layout handles follow to the new lines.
- A picture that took longer than 100 ms at its whole size is drawn at the size the canvas shows it, and again in more detail after zooming in (`PreviewEngine.Picture`). Other pictures stay as they were.
- The outline works out each place from the parent's (`ViewportTransforms`).
- The hidden window is drawn in software until it is used, so a render no longer waits for the graphics card. Binding messages go to the debugger output only when a debugger is attached.
- Between the editor and the .NET host, System.Text.Json replaces Newtonsoft.Json. No package was added, and the .NET Framework host keeps its own.
- Sample data looks up the fields of each type once instead of once for each object.
- A view that rendered within 200 ms is drawn again 200 ms after the last key instead of 400. Text with an open tag still waits the 400.

Milliseconds from the request to the answer in the client, main at 94a2647b → this change, Release builds on a Ryzen 9 5900X. Each number is the middle of nine edits (four or five for `MainWindow`), and the two numbers are two runs, old and new in turn. The typing pause comes on top.

| View | An edit that changes a value | An edit that only moves text |
| --- | --- | --- |
| Small: `DevOpsSignInView`, 51 elements | 117, 112 → 74, 62 | 113, 113 → 20, 19 |
| `GitBranchesView`, 199 elements | 195, 215 → 110, 109 | 196, 190 → 17, 17 |
| Medium: `PerformanceProfilerPane`, 1,221 elements | 470, 373 → 265, 278 | 347, 363 → 24, 24 |
| `MainWindow`, 9,015 elements, shown at 60 % | 3,555, 3,376 → 1,408, 1,353 | 3,456, 3,306 → 59, 67 |
| `MainWindow`, shown at 100 % | the same → 2,354 | the same → 55 |

At their whole size the pictures of all four views, and the outlines with their places and source positions, are byte for byte those of the old host. The editor itself took 38 to 100 ms to show the answer for `MainWindow`, because it counted the errors again for each message in the list. It takes about 4 ms now, without the controls that show it.

`MainWindow` cannot be drawn on this branch as it is, because of how the designer finds resource dictionaries here. For the measurement the addresses in all four views were written out in full and `x:Shared` was left out, for the old host as well.

| Check | Result |
| --- | --- |
| `WpfStudio.sln`, Debug, with the net48 host | Built without warnings |
| Preview | 408 of 408 |
| Runtime | 155 of 155 |
| Shell | 2,158 of 2,158 |
| NativeView | 69 of 69 |
| `ShellSmokeTests` in a real window: designer, layout editing, appearance and scenarios, each by itself | Passed |

New tests compare an edit that kept the view with a full render of the same text: outline, picking, bindings, resource origins and layout handles. Others cover what must still render (a changed value, space that counts, a changed file the view names, a temporary property value, **Refresh**), smaller and sharper pictures, a drag that goes on while a sharper picture arrives, the typing pause, and both hosts.

Not measured or known to be limited:

- The time on the screen in the running IDE. The numbers end when the client has the answer.
- .NET Framework projects, which were tested but not timed, and Visual Studio's own designer.
- The first picture of a file is always drawn at its whole size, and so is one that has not yet been found to be slow.
- Space put between two tags that had none between them counts as a change, because it can be one in WPF, so that edit renders.
- One drawing of `MainWindow` took 5.7 to 5.9 s now and then, with the old host and the new. The cause was not found.

## The designer finds references, and waits less for them (2026-12-24)

What kept views from being drawn, and what kept the designer waiting:

- A view was loaded under its file's address, so `/Themes/Colors.xaml` was looked for at the root of the drive, and a neighboring dictionary was read without the project's types. It is now loaded under the address it has in the build, and `PreviewProjectFiles` reads a file from the project folder when it is newer than the build or not in it. `x:Shared`, which only compiled XAML may have, is left out.
- A build outside the project's folder was refused.
- MSBuild was started once for each project the view's project references, before anything was drawn, for every view opened and every Refresh. `PreviewReferenceGraph` asks one process about all of them, `PreviewReferenceCache` keeps the answer while its files are unchanged, and the view is drawn meanwhile. The preview process says when it missed a library (`PreviewSnapshot.LacksLibraries`), and only then can the answer make the designer draw the view again.
- Any file written into the output folder replaced the preview process. `PreviewOutputFiles` leaves out what a running program writes.

Release builds, main at 94a2647b → this change, on a Ryzen 9 5900X:

| | Before | After |
| --- | --- | --- |
| WpfStudio.App's own XAML files that are drawn, of 163 | 127 | 161 |
| Views drawn of a small project built to a folder beside it, of 6 | 0 | 6 |
| References of WpfStudio.App (11 projects), first time | 7,980 ms, 2 false warnings | 1,652 ms |
| References of a project with 9 others | 7,061 ms | 1,274 ms |
| References of an old-style .NET Framework project and its library, Visual Studio's MSBuild | 1,006 ms | 390 ms |
| The same question again, nothing changed | as the first time | 6 to 19 ms |
| Drawing a view again after a line was added to a log in the output | 839 to 851 ms, new process | 69 to 76 ms, same process |

Every library and folder the old way named is named by the new one, for these three projects and for the net48 build of WpfStudio.PreviewHost, where it also names one the old way missed. No view that was drawn before fails now. The two files that still fail, `DesignerPane.xaml` and `MemoryProfilerPane.xaml`, run code of their own that does not expect sample data.

Tried by hand in the running IDE, both versions as Debug builds on the same projects, driven by the same script. Seconds from asking for the preview to its picture or its error, each measured once:

| | Before | After |
| --- | --- | --- |
| `ApiRunnerView` of WpfStudio.App, the first view opened | 10.6, error | 3.6 |
| `MainWindow` | 8.8, error | 6.6 |
| `PullRequestsView` | 8.3, error | 0.2 |
| A view with rooted sources, in a project with 9 others | 7.4, error | 1.0 |
| The same view in a project built to a folder beside it | 1.1, error | 0.9 |
| A view that needs a library the build does not copy, first and second time | 1.5, 1.5 | 1.4, 0.9 |
| **Refresh** of that view | 0.7 | 0.1 |
| An edit after a line was added to a log in the output, without the typing delay | 0.8, new process | 0.1, same process |

A theme that was saved with another color and not built showed on **Refresh**, and one with a mistake in it was named in the error, with the position. This trial also found that the first view of a project was drawn twice when its references include a HintPath folder, which the tests had taken for right.

Not measured: projects built against DevExpress, and Visual Studio's own designer. A scenario still gets a new process for each drawing, because its factories may keep state.

## Opening a solution with several tabs (2026-12-23)

What held up the tabs after the project model was there, found with `tools/StartupBench`, a new tool that replays what the IDE asks of the language worker when a solution opens:

- The client held the lock that orders edits while the worker analyzed a tab, so every other tab's text waited for that analysis, and with it for the XAML pages of the whole solution. Only the text goes under the lock now (`WorkspaceClient.UpdateDocumentAsync`). The diagnostics are a request of their own (`AnalyzeDocumentAsync`), for up to six files at once. An edit to a method body in another tab leaves a running analysis valid.
- The compiler and the project's analyzers went through a file one after the other. They now do so at the same time, and are reported in the same order as before.
- After a start from the saved model a project was compiled when something first asked for it. When MSBuild does not have to refresh that model, the worker now compiles every project in the background, on half the processors.

Milliseconds since the load was asked for, main at 480d44cf → this change. Each number is the middle of two starts. Both versions ran at the same time, each on 12 of the 24 logical processors (Ryzen 9 5900X), and once more with the halves swapped, because other work was running on the computer. The worker was published with ReadyToRun, as in a release. With 8 tabs, 2 are XAML pages.

| Saved model, no project changed | WpfStudio.sln (47 projects), 8 tabs | WpfStudio.sln, 1 tab | 40 generated projects, 8 tabs |
| --- | --- | --- | --- |
| First C# tab analyzed | 21,523 → 7,145 | 17,327 → 16,701 | 7,908 → 4,987 |
| Every tab analyzed | 30,876 → 21,168 | the same | 8,191 → 6,899 |
| Last time a tab was analyzed again | 33,830 → 21,168 | 19,943 → 16,701 | 12,761 → 6,899 |
| Reference counts in every tab | 31,771 → 27,284 | 26,996 → 22,228 | 21,699 → 20,789 |
| XAML of all projects checked | 35,555 → 23,082 | 23,229 → 19,004 | 16,704 → 12,232 |
| Longest wait of one request for another's turn | 11,971 → 62 | 14,180 → 17 | 4,403 → 88 |
| A file opened 12 s after the load, until analyzed | not measured | 3,863 → 2,411 | not measured |

| WpfStudio.sln, 8 tabs | Saved model, refreshed by MSBuild | Full MSBuild load |
| --- | --- | --- |
| Project model there | 2,544 → 2,601 | 31,134 → 30,915 |
| First C# tab analyzed | 22,137 → 9,713 | 34,966 → 34,194 |
| Every tab analyzed | 30,999 → 26,996 | 43,631 → 38,107 |
| Last time a tab was analyzed again | 61,090 → 49,893 | 48,942 → 38,107 |
| Reference counts in every tab | 34,354 → 33,738 | 44,354 → 42,023 |
| XAML of all projects checked | 63,428 → 50,596 | 50,957 → 37,761 |

What each change does by itself, measured the same way against the one before it:

| Change | Measured |
| --- | --- |
| Diagnostics outside the lock | First C# tab of 8: 20,482 → 7,078 in WpfStudio.sln, 7,830 → 5,347 in the generated solution |
| Compiler and analyzers at once | One analysis after an edit in a method body: 427 → 319 (`WorkspaceClient.cs`), 209 → 168 (`UiTestRecordCodeGenerator.cs`), 2,667 → 2,109 (`EditorViewModel.cs`, one run). First C# tab of 8: 5,408 → 5,064 in the generated solution, no difference in WpfStudio.sln, where 8 tabs already keep the processors busy |
| Compiling ahead | In WpfStudio.sln, reference counts with 1 tab 24,803 → 22,130 and with 3 tabs 26,928 → 23,261; a file opened later 2,955 → 2,273 and 5,589 → 4,342. No clear difference with 8 tabs, and none in the generated solution. When MSBuild refreshed the model it showed no clear gain (reference counts 32,185 → 31,476, sooner in one start and later in the other; every tab analyzed 25,423 → 26,994), so it is left out there |

With 8 tabs in WpfStudio.sln the worker used 171 s of processor time instead of 140 s, and 296 s instead of 249 s when MSBuild refreshed the model. Its peak was 2,319 MiB instead of 2,419 MiB, and 3,392 MiB instead of 3,546 MiB. Compiling ahead by itself added up to 200 MiB.

Output now says when MSBuild runs at every start because a project cannot be part of the saved model, and names the project and the reason (`SolutionCache.LeftOut`). Main already had two more ideas of the branch these come from: leaving a file alone that is opened with the text it has on disk, and compiling the projects with pages concurrently.

## Checking the disk without reading it (2026-12-25)

Every 15 seconds, and before each Find References and Rename, the language worker verifies the closed source files against the disk. It read all of them each time: 29 MB for WpfStudio.sln. It now keeps each file's change time from when it was read (`FileChangeStamp`) and leaves a file alone while that is the same.

- The change time is not the last write time. It also moves when a program sets the write time back, or renames another file over this one, and tests cover both.
- A stamp counts only once the change is more than three seconds old, because two writes can share a tick of the clock.
- Files on a share or on another file system than NTFS and ReFS are read each time, as before. So is a file that something says changed.

Milliseconds, main at 94a2647b → this change, WpfStudio.sln (47 projects, 2,898 C# and XAML files), Release, one version after the other (Ryzen 9 5900X):

| | Median | Worst |
| --- | --- | --- |
| Check with nothing changed (10 runs) | 366 → 138 | 558 → 150 |
| Processor time of the worker for one check (mean of 10) | 872 → 220 | |
| `FindReferencesAsync` for `WorkspaceSnapshot`, 155 uses (9 runs) | 403 → 206 | 469 → 228 |

WPF Explorer filled its list one row at a time. With the list shown, refreshing it took 60 → 11 ms with 5,000 items and 164 → 17 ms with 20,000, and one key in its filter 30 → 12 ms and 96 → 16 ms (medians of 9; a test ran beside the measurement of main). The items were generated, in a plain `ListBox` bound to the real view model, in a window placed beyond the edge of the screen; WpfStudio.sln itself has about 1,800.

Tried for the worker's memory, about 1.9 GB with six files open, and left out: `GCConserveMemory=7` saved 6%, four heaps used more, and the workstation collector saved 17% for about 10% more processor time.

Not validated: the running IDE's window, and Find References as the IDE's own pane asks for it.

| Check | Result |
| --- | --- |
| `WpfStudio.sln`, Debug | Built without warnings |
| Workspace | 2,781 of 2,782 with 1 skipped |
| Shell | 2,144 of 2,144 |

New tests cover edits, closing a file, closing the solution and a refreshed model while a tab is analyzed, the order of the diagnostics, compiling ahead, and the message about the saved model.

Not validated:

- Nobody used the window. The numbers are the worker's and its client's, with the tabs' requests replayed by the tool, not times on the screen.
- The other test projects and CI have not run.
- Two starts for each number tell a large difference from none, but not one of 5 %.
- The worker analyzes one file at once for every three processors, up to six. With the 12 it had here that is four; neither six nor fewer than four was measured.
- The numbers for an unchanged saved model and for a full load, and the gain of each change, were measured before compiling ahead was left out of starts that MSBuild refreshes. That changes nothing for the first two kinds of start, so they were not measured again.

## Projects, solutions, branches, settings, privilege levels and control showcases (2026-12-22)

Projects sorted by name with pinning and hiding, a solution switcher and a branch panel in the status bar, grouped settings with an Agents menu, sample states and values in the designer, and a window that shows a view by itself, records it and makes a narrated video and a page about it, also for a coding agent.

Tried in the running application, a Debug build with a data folder of its own, on a scratch solution of six projects in a Git repository, driven through UI Automation:

- Pinned a project, hid two, brought them back. Switched to another solution of the repository by typing part of its name and Enter.
- Created a branch and switched to it from the status bar, with stashes and worktrees listed.
- Opened a view and a control in a showcase, drafted the steps, made the video (14 s, 1280 x 720, H.264, with a Windows voice), recorded by hand and stopped, opened both in the window's player, and saved a picture (840 x 1000 for a 420 x 500 view).
- Changed the steps and closed the window, and closed the whole application: both times the steps were there again. **Discard my changes** went back to those of the last video.
- An MCP client called `xaml_usage_describe`, `xaml_usage_video` and `xaml_sample_values` on the running application and got the pictures and the page.
- The main window, the showcase, the Agents menu and the settings in the light and the dark theme.

The report behind the privilege level change was an error that mentions memory corruption when WpfStudio runs at the wrong privilege level. That message was not reproduced. The four worker processes were started with a normal, a restricted and a low integrity token; they worked with the first two, and with the last they failed with ordinary errors. What was found and fixed are messages that hid the cause: a refused worker connection lost its reason, and the runtime's text for an access violation, `0x80070057` on attaching to a program that runs as administrator, and `0x800702e4` on debugging one that requires it were shown as they came.

Two independent reviews of the change found 23 problems, all fixed, most of them with a test: among others, changes brought to another branch lost what was staged, a dirty submodule made an older stash look like the new one, a second view of the same name replaced the first one's files, and a view that hangs stopped a recording for good.

| Suite | Result |
| --- | --- |
| Core, Workspace, Shell | 4,967 of 4,967; 2,766 of 2,767 with 1 skipped; 2,144 of 2,144 |
| Api, CodeAssist, Database, Inspection, Mcp, Profiling, Runtime | 1,882 of 1,882 |
| Preview, NativeView | 374 of 374; 68 of 68 |
| App.Tests (the real window) | 3 of 3 |

After these runs the automated review of the pull request found that a cancelled video had already replaced the script of the one before. With that fixed, the 43 tests of showcases, recordings and their MCP tools were run again here, and the rest in CI.

Not validated:

- WpfStudio itself was not run as administrator on this workstation. The messages for that case are covered by tests with the error codes Windows gives.
- **Document with the agent** was not pressed with a real coding agent; its prompt and the tools it names were tested separately.
- No video was made on a computer without Media Foundation or without a voice. Tests that need them are skipped there.
- The pictures were looked at, the narration was not listened to.

## Start-up and opening a solution (2026-12-22)

WpfStudio reopened the last solution at every start, and Solution Explorer, the tabs and the reference counts waited for the language worker to load the whole solution first. What held it up:

- The tree and the tabs came only after the worker's load. They now come from the saved project model or, the first time, from the solution and project files (`SolutionOutline`), and the load goes on behind them (`WorkspaceLifecycleCoordinator.FinishLoadAsync`).
- Every start from the saved model was followed by a full MSBuild load that replaced it 15 to 35 s later and had everything analyzed and counted again. The model is now saved with a fingerprint of what it was made from (`ProjectFingerprint`), and MSBuild only runs when that no longer matches.
- `SolutionCache` saved nothing, and said nothing, when one project was not C# or could not be evaluated, so such a solution never had a saved model. The others are now saved.
- Opening a file with the text it has on disk counted as an edit: each restored tab had the XAML pages of all projects worked out again. A file of a project without pages also waited for the pages of all the others.
- A build from source compiled Roslyn again at each start of the worker (`src/Shared/PrecompiledPackages.targets`).

Milliseconds since the process started, Debug builds, one start each, with two tabs in MetricsApp (28 projects) and one in WpfStudio.sln (47 projects). "Next start" is a start with a saved model and no project changed. The last solution was reopened by naming it on the command line.

| | MetricsApp, first load | MetricsApp, next start | WpfStudio.sln, first load | WpfStudio.sln, next start |
| --- | --- | --- | --- | --- |
| Solution tree | 18,055 → 3,315 | 3,967 → 2,087 | 38,349 → 2,216 | 3,978 → 2,290 |
| First tab | 18,930 → 3,643 | 4,140 → 2,419 | 46,457 → 2,565 | 5,115 → 2,658 |
| Reference counts on screen | 22,545 → 18,493 | 12,027 → 2,416 (last session's) | none by 58,000 → 49,049 | none by 45,000 → 2,658 (last session's) |
| First file analyzed | 21,437 → 17,406 | 9,408 → 6,423 | 49,598 → 36,138 | 32,597 → 11,498 |
| Counted again | | 12,027 → 8,002 | | none by 45,000 → 32,804 |

The first-load columns were measured before the last two changes to the worker (files opened unchanged, and counting several declarations at once).

| Suite | Result |
| --- | --- |
| Core, Workspace, Shell | 4,922 of 4,922; 2,751 of 2,752 with 1 skipped; 2,086 of 2,086 |
| Api, CodeAssist, Database, Inspection, Mcp, Preview, Profiling, Runtime | 2,213 of 2,213 |
| NativeView | 67 of 68, then 68 of 68; `RealHostBoundaryMovesToActualIdeTabStops…` failed once and passed twice alone |
| App.Tests (the real window) | 3 of 3 |

With `WPFSTUDIO_TEST_EDITOR_ONLY=1` the window test stops at `ShellSmokeTests.Navigation.cs:66`, waiting for a completion popup, on this branch and on main at a72f0742 alike. The whole test passes.

Not validated:

- Nobody used the window by hand. The times come from marks in a scratch copy of the code, not from watching the screen.
- CI has not run. A first build restores the crossgen package and compiles the worker's packages, about 15 s more.
- The language worker was published with and without ReadyToRun, and neither was started. `tools/Publish.ps1` was not run.

## The terminal's browser profile follows the data folder (2026-12-17)

The window test's retained-panes step (`ShellSmokeTests.VerifyRetainedPanesAsync`, `ShellSmokeTests.Panes.cs:65`) and both browser cases of `TerminalRenderingTests` failed whenever a WpfStudio with a terminal session was open on the same machine. A trace of the renderer, taken out again, showed why. Every `CreateCoreWebView2ControllerAsync` in the test host returned 0x8007139F, so the terminal showed "Terminal renderer could not start", and each showing of the pane built another `WebView2` that failed the same way. That is the browser the test reported as a different instance, missing or new; nothing was late. Every terminal used one profile folder, `%LOCALAPPDATA%\WpfStudio\WebView2`, whatever its data folder was. A profile has one browser process, and that process serves only programs set up like the one that started it. WpfStudio and its browser were per-monitor DPI aware and the test host was system aware; a second WpfStudio from the same build shared the profile without trouble.

`TerminalSurface.DataFolder`, an inherited attached property, now says where the profile goes. The main window binds it to the shell's data folder, and without it the profile is under `AppPaths.DataDirectory`. An installed WpfStudio keeps its profile where it was. With `WPFSTUDIO_DATA_DIRECTORY`, and in the window test, the profile is in that data folder's `WebView2`. The tests remove their profile once the browser has let go of it.

Measured on this workstation with `WPFSTUDIO_TEST_DESIGNER_ONLY=1` (about 18 s a run), WebView2 Runtime 159.0.4402.55:

| Condition | Before | After |
| --- | --- | --- |
| No WpfStudio open | 3 of 3 passed | not run, see below |
| A WpfStudio of the old build with a terminal session, holding the shared profile | 0 of 3 | 5 of 5, and 5 of 5 once more on the final code |
| That WpfStudio closed, another one without a terminal still open | not run | 5 of 5 |
| `TerminalRenderingTests` with the old build's terminal open | 0 of 2 | 3 of 3, one of them new |

- The whole of `WpfStudio.App.Tests` passed once, 3 of 3 in 291 s, with the old build's terminal open throughout and `WPFSTUDIO_TEST_STARTUP_BUDGET_SECONDS=15`.
- The built application, started with `WPFSTUDIO_DATA_DIRECTORY` set to an empty folder: its browser ran on `WebView2\EBWebView` in that folder, where the old build used `%LOCALAPPDATA%` in the same situation. A PowerShell session opened from **New terminal** and showed its prompt. `echo WPFSTUDIO_INPUT_OK-$(6*7)` and Enter, sent as key events over the browser's debugging port, came back as `WPFSTUDIO_INPUT_OK-42`.
- The new `TerminalRenderingTests` case checks both places without a browser: `AppPaths.DataDirectory` when no ancestor names a folder, and an ancestor's folder when one does.
- Five window-test runs left no profile behind in their data folders, and the Runtime tests none in the temporary folder. A new profile was 3.6 MB.
- The 16 terminal cases of `WpfStudio.Runtime.Tests` passed on the final code. The other test projects were not run.

Not validated:

- Which difference between the two programs the browser refuses. The DPI awareness differed and a like-for-like second WpfStudio was accepted, but no run changed that one setting alone, and Microsoft's pages name only the environment options.
- A run after the change with no WpfStudio open at all: one that was not this work's to close stayed open. It had no browser on any WpfStudio profile.
- An installed WpfStudio on its usual data folder, which would have written to this workstation's real settings. The location there is checked by the new test and by reading.
- A terminal in a floating pane. It takes the folder the way it takes its data context, through the docking manager, but none was floated.
- Two WpfStudio windows of which one runs elevated. They still share one profile, and the browser may refuse the second as it refused the test host.
- The built application's check passed an extra browser argument for the debugging port; a session without it was opened and showed no failure message, and nothing was typed into that one.

## Room for the rows above members (2026-12-16)

A C# file was drawn twice: first its code, then, once the reference counts had arrived, the code again with a row above every type and member, each pushing the rest down. `EditorSurface` now finds the declarations itself before its first layout, with `CSharpDeclarations`, and leaves each row its room with bars in it. The counts and the Git history only fill the rows. The change margin beside the line numbers always has its width too, because it used to push the code sideways when Git answered.

An edit that replaced a member's name, or the first word of its declaration, used to take its row away until the next counts, so the code moved up and then down again. The row now stays while its line still starts where it did, or while only the start of that line is typed over. After a larger replacement, such as a rename throughout the file, the declarations are looked for again and get bars.

- `LensDeclarationTests` compares `CSharpDeclarations` with the worker's own rule over every C# file of this repository: 1,083 files with 18,053 declarations, none missed and none too many. Reading all of them took 367 ms, the slowest 4.8 ms. Other repositories on this workstation, without their files that use `#if`, gave about 16,000 more declarations and no difference.
- `EditorLensRowTests` measures the top of every line before and after the counts, after edits made before they arrive, in a tab shown again, and when the counts or the Git history cannot be had. It also types over a name, an attribute and a modifier character by character, and replaces several declarations in one edit.
- `WPFSTUDIO_TEST_CODELENS_ONLY=1` with `WpfStudio.App.Tests` opens a file with a real worker and a real repository, compares where every line stands in the first drawing and in the last, and writes `codelens-reserved.png` and `codelens-counted.png` to `artifacts/screenshots`. It passed in the dark and in the light theme. With the room turned off it failed as expected: the first declaration moved down by 15 px and the second by 30. It then types over a method's name and modifier and compares every drawing until the new counts are in: the old code moved the lines below by 15 px at the first character, the new code never did.
- The Core, Workspace, Shell and App suites passed. The other test projects were not run.

The code can still move once in three cases. Which branch of an `#if` applies is guessed, since the project's symbols are known only to the worker. A new file the project model does not list yet gets no room. With the reference counts turned off, a file outside Git gives its room back when Git has answered.

## Refactorings that ask for choices, and a light bulb (2026-12-17)

**Ctrl+.** in C# now offers **Generate constructor…**, **Generate Equals and GetHashCode…**, **Generate overrides…**, **Extract interface…** and **Pull members up…** on a type's header or a member's declaration. They are WpfStudio's own, on Roslyn's public API, because Roslyn's versions ask through internal option services. A form asks for the members, toggles, interface name or destination; the worker computes the edit and returns it as a quick action's edit, so the existing change review applies it. The **Code** menu and the command palette open the same form. A light bulb in the editor margin marks the caret line when **Ctrl+.** would offer something there.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: no form, menu, margin or light bulb was seen.

- Ran: `CSharpMemberRefactoringTests` in Workspace.Tests, 42 of 42. They apply each refactoring to small sources and compile the result: where offers appear and where not (headers and member declarations, not bodies, the space between members or outside types); constructors from fields, auto-properties and get-only properties, with null checks, in a struct, a generic abstract nested class, a partial class over two files, a record without a primary constructor, refused when the same constructor exists and not offered with a primary constructor; Equals and GetHashCode with `IEquatable<T>` and operators, loaded and called to check that equal values are equal and others not, and that `float`, `double` and nullable members holding NaN still equal themselves with equal hash codes, in a struct of nine fields (`HashCode` builder), with a base class that overrides Equals, and not offered for records, a type that overrides either method already, or one with its own typed `Equals` or `IEquatable<T>`; overrides of abstract and virtual methods, properties with a protected setter, an init-only one, an indexer and a generic method with a `class` constraint, with sealed and already overridden members left out; extract interface to a new file (namespace, usings it needs and none it does not) and into the same file for a private generic nested class and for top-level types in a file-scoped, a block and the global namespace and nested ones in the first two, and refused names; pull up to a base class in another file (with the `using` it needs and private members made protected), as abstract members, and to an interface (another implementer named, the new error listed, a field refused); members that changed meanwhile and an empty choice refused.
- Ran: `MemberRefactoringWorkerTests`, 2 of 2, through the real worker process on a restored class library: the offers and an extract interface to a new file come back as a version-checked edit and a created file; a refusal carries its sentence; a stale buffer is refused; the light bulb's probe finds the fix for an unknown type and reports it as a fix. The probe is asked with Ctrl+.'s own 8-second budget, so the test checks what it finds, not how fast. `LanguageFeatureWorkerTests` and `CodeActionCatalogTests`, which cover the quick actions path this reuses, 22 of 22.
- Compiled only, with 0 warnings and 0 errors: `WpfStudio.App` and `WpfStudio.Shell.Tests`, which has 3 new tests in `MemberChoiceFormTests` (the form's defaults, switching refactorings, select all and none, the name check, the request it sends, a refusal kept in the form). None of them ran. `WpfStudio.App.Tests` is not changed and was not built.
- Checked by reading: every resource key, style, converter, glyph name and binding path in `MemberChoiceOverlay.xaml` and the new Code menu items; that the overlay's host in `MainWindow.xaml` is a collapsed `ContentControl`, so the form is built when first opened and adds nothing to startup; that a failure of the member refactorings request does not hide Roslyn's quick actions.

Not validated:

- Anything on Windows: the form and its keyboard use (Enter, Esc, Space on a member, Tab order, focus on the name box or the first member), the menu entries, the light bulb's drawing, place, colours in both themes and click, and the change review of these edits, including a new file created by extract interface.
- How often the light bulb's probe runs and what it costs: it asks 500 ms after the caret rests, with a 400 ms budget for diagnostics and again for refactorings, on every processor. It was not measured on a real solution, and with that budget it can miss an action that Ctrl+. finds.
- Line endings: generated code uses the file's own, but the formatter may use the system's where it breaks lines.
- Pulling up members that use the derived type's own type parameters, or members of a generic base, beyond the new errors the review lists.

## Work on one project of a large solution (2026-12-17)

**Build > Build project** (Ctrl+B) builds the project of the active file, the selected project or the startup project, and the projects it references. **Project only** in Solution Explorer builds it without them. **Choose projects to load…**, **Unload project** and **Load project** decide which of a solution's projects load. The choice is kept for each solution, and a `.slnf` file opens like a solution. A setting decides what Run and Start debugging build first.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: no window, menu, overlay or keyboard shortcut was seen.

- Workspace tests of this change pass: `SolutionFilterTests`, `PartialSolutionTests`, `ProjectBuildsTests` and `PublicSurfaceTests`, 38 of 38. They cover reading `.sln`, `.slnx` and `.slnf`, writing a filter, the reference closure, a load of chosen projects on real MSBuild, the cache kept apart for each choice, a filtered build that leaves a broken project alone, a project-only build after its references were built once, and the messages for a build that misses a reference.
- A test fixture solution without configuration sections built nothing, alone or through a filter, and so did MSBuild run by hand on the same file. That is MSBuild's behaviour, not the filter's. The fixture now has the sections, as Visual Studio and `dotnet sln` write them.
- Load time of this repository's `WpfStudio.sln`, cold, each load in a new worker with an empty cache, measured once with a throwaway test that is not part of the change: all 47 projects in 29.9 s and 30.5 s; `WpfStudio.Core` chosen, which loads 3 projects with what it references, in 8.8 s and 8.3 s. The full load reported 19 errors that the filtered load did not. They were not looked into: they come from projects the filter leaves out, and this machine cannot build the Windows ones.
- A `.slnx` solution loads and builds only the chosen project and what it references, through the same temporary filter.
- A review found that Save as solution filter, over an existing filter, dropped its projects in other languages and the ones that had not loaded. `SolutionFilterTests` now saves over a filter with a C++ project, a database project and a project the solution lacks, and only the C# projects loaded or unloaded since change. A filter listing a project of the solution in another language is no longer reported as missing it; that test failed before the fix.
- The same review found that a rename with a project unloaded changed only the loaded projects and reported success. `PublicSurfaceTests` checks which edits change what another project can use: public, protected, and internal with `InternalsVisibleTo`, parameter names and a record's parameters count; private, local and added declarations, and a declaration moved to another file, do not. A real rename of a public property reports it and one of a private handler does not (`XamlSymbolIntegrationTests`), and an added `using` reports nothing (`LanguageFeatureWorkerTests`). The three cases of `PropertyAndEventRenameProduceMarkupThatBuildsAsRealWpf` in that class fail here before any rename, because restoring a WPF project on Linux needs `EnableWindowsTargeting` (NETSDK1100).
- Compiled only, not run: `WpfStudio.App` (0 warnings, 0 errors), `WpfStudio.Shell.Tests` with 8 new tests in `ProjectScopeTests` (the question before an edit that an unloaded project could miss, the picker, explorer nodes of unloaded projects, which project Build project picks, the setting saved and restored, and unload and load on a real solution). `WpfStudio.App.Tests` is not changed and was not built.
- Checked by reading: every resource key, converter, icon name and binding path in the new and changed XAML; that the existing palette entries "Build", "Rebuild" and "Clean" keep their labels, which other tests look for.

Not validated: any of it on Windows or in the window; a filter saved over keeps its entries but not its comments; quick actions that only open a dialog or delete files are refused as before, so they were not checked for unloaded projects; the shell tests above; Visual Studio's MSBuild, where a project-only build uses `BuildProjectReferences=false` instead of `--no-dependencies`; debugging with "Nothing" chosen before running; large solutions other than this one. With a partly loaded solution and no language service, **Run all tests** runs `dotnet test` on the whole solution. Find in workspace and quick open still search every file in the folder.

## Run with Hot Reload (2026-12-17)

**Debug > Run with Hot Reload** (Alt+F10) runs the startup project under `dotnet watch run --non-interactive` with the chosen configuration, framework and launch profile, through the same process code as Run. A toolbar chip and banner follow its output; Restart starts `dotnet watch` again; Stop and Shift+F5 end the process tree.

Everything here was done in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting=true`. No WPF code ran: no window, toolbar, chip, banner, menu or shortcut was seen, and no WPF app was run under `dotnet watch`.

- Captured first: `dotnet watch` 10.0.405 on a small console program, with stdout redirected, in five runs: with `--non-interactive` (a supported edit, a rude edit, a compile error and its fix), without it (a program that exits, a top-level change, a local function's new parameter, a new base class), with `DOTNET_WATCH_SUPPRESS_EMOJIS=1`, Release, a launch profile and a compile error before the first start. The fixtures in `DotnetWatchOutputTests` are that output. Without `--non-interactive`, the rude edit asks "Do you want to restart your app?" on the console and ignored a `y` written to redirected standard input, so the IDE cannot answer it: it runs non-interactive, where `dotnet watch` restarts the app itself, and Restart ends and starts `dotnet watch`. Release printed "Project does not support Hot Reload: 'Optimize' property is 'True'" and restarts on save. `--configuration`, `--framework` and `--launch-profile` reached `dotnet run` (the profile's arguments and environment variable were seen in the program's output).
- XAML: the SDK's `DotNetWatch.targets` watches `Compile` and `EmbeddedResource` items and the project file, so a WPF `Page` (`.xaml`) is not watched; XAML Hot Reload of a running WPF app is a Visual Studio feature. The README, release note, tooltips and chip tooltip say XAML edits need a restart. Not tried with a WPF project, which cannot run here.
- Ran: `DotnetWatchOutputTests` in Core.Tests, 28 passed (every message of the fixtures classified, unknown lines tolerated, the symbol before a message as emoji, `:`, `??` or code-page-437 bytes, project and exit code, the chip through each run, the banner after an exit and after a change that needs a restart, diagnostics read without the watch prefix, the watch command line).
- Ran once, with a throwaway test that is not part of the change: `BuildService.WatchAsync` on the console program. It reached "Waiting for changes", reported the compile error of a save with its file and line as a diagnostic, applied the fix, and on cancellation returned Cancelled with no `dotnet watch`, `dotnet run` or program process left. That run found that a save without code changes prints "No managed code changes to apply.", which now counts as watching.
- Compiled only, with 0 warnings and 0 errors: `WpfStudio.App`, `WpfStudio.Shell.Tests` with 3 new `HotReloadViewModelTests` (chip and tooltip through a run, the auto save hint, Restart cancelling the current run, Dismiss, the end of a run).
- Checked by reading: every resource key, brush, converter, icon name (`Refresh`, `Restart`, `Warning`, `Close`) and binding path in `HotReloadStatus.xaml`, the run toolbar, the Debug menu item and the Alt+F10 key binding.

Not validated: anything on Windows; a WPF app under `dotnet watch` (that C# edits in a view model or code-behind apply, and what a saved `.xaml` does); the toolbar layout with the chip and banner in a narrow window; Shift+F5 stopping the run through the window's key handler; the output's encoding on Windows (the IDE sets `DOTNET_WATCH_SUPPRESS_EMOJIS=1`, and the parser does not depend on the symbol); killing the process tree on Windows, which Run already relies on.

## Language requests while the project model is replaced (2026-12-16)

A workspace opened before starts from its saved model, and the model MSBuild then loads replaces it seconds later. The worker forgets the open buffers at that moment, until the client replays them. A request in between was refused with "Document version is stale; synchronize the buffer and retry.", and a completion list asked for just before came back empty. In the editor that was a popup that never opened, with the message in the status bar. `WorkspaceClient` now holds such requests until the buffers are replayed, and asks again when the model was replaced under one. Requests about syntax alone carry their text and do not wait.

- `SolutionCacheTests.RequestsAreAnsweredWhileARefreshReplacesTheModel` asks without pause through five refreshes. With the old client it failed in 5 of 5 runs, with the refusal or an empty list; with the new one it passed in 8 of 8. In a separate count over 25 refreshes, the old client returned 13 empty lists and the new one none.
- The window test (`ShellSmokeTests`) failed for the same reason in three places, depending on when the refresh landed: the refusal, a XAML check that started again while its status was compared (also on CI), and a popup that closed. With the refresh delayed on purpose, the old test code failed at 3 and at 4 seconds. The sections that check popups and statuses now wait until the refresh is done; the others still run through it.
- Not explained: with both changes, the completion section failed once in 42 runs, waiting for a popup after the refresh had ended. The test now says where the keyboard was when that happens.

## Visual Studio keymap and editable shortcuts (2026-12-17)

Visual Studio's two-key shortcuts now work for commands the shell has (Ctrl+K, Ctrl+C and Ctrl+K, Ctrl+U comment and uncomment, Ctrl+K, Ctrl+D formats, Ctrl+R, Ctrl+R renames, Ctrl+K, Ctrl+K toggles a bookmark, Ctrl+M, Ctrl+M folds the block at the caret, Ctrl+M, Ctrl+O collapses all regions, and others), and Settings > Keyboard shortcuts can change any listed shortcut. The window's own key bindings are read at run time as the defaults; changes from `keymap.json` in the data folder change their gestures, remove them or add new ones. `MainWindow.xaml` is not changed.

Everything here was done in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting=true`. No WPF code ran: no key was pressed in a window, no chord ran a command, and the Settings page was not seen.

- Ran: `KeymapTests` in Core.Tests, 43 passed. They cover reading and writing shortcut text (`Ctrl+K, Ctrl+C`, `Ctrl+,`, `Ctrl+,, Ctrl+K`, `Alt+\`, `Shift+Alt+=`, WPF's two names for one key), refusing text that is not a shortcut and shortcuts that would type a character, the chord wait (arm, complete, cancel, modifier keys alone, repeats, places where no chord may start, the timeout), the map (changes, removing a default, reset, reset all, changes for commands this build lacks kept but unused), conflicts that name the other command including a one-key shortcut that is the first key of a chord, reassigning (which also takes a colliding shortcut from the command itself, so its own Ctrl+K, Ctrl+C cannot swallow a Ctrl+K given to it), the catalog's names, and `keymap.json`: round trip, a damaged file falling back to the defaults with a message and kept as `keymap.json.bak` before the next save, and unreadable entries left out and named.
- Compiled only, with 0 warnings and 0 errors: `WpfStudio.App`, `WpfStudio.Shell.Tests` and `WpfStudio.App.Tests`. Shell.Tests has 12 new tests in `KeyboardShortcutsViewModelTests`: the rows and the filter, recording one key, a two-key chord and a first key taken alone after the pause, a held key's repeats not taken as a second key, a key that would type refused and Esc, a conflict named with Reassign and Cancel, the first key of a chord as a conflict, a code-editor key as a warning only, a shortcut that would end one of the command's own named and replacing it, removing and Reset all after asking, `keymap.json` read back and a damaged one reported, the palette showing a changed shortcut, and the status-bar line while a chord waits. `ShellSmokeTests` gains one check that the Settings page lists Comment selection with Ctrl+K, Ctrl+C after the window has loaded. None of these ran.
- Checked by reading: every resource key, style, converter, icon name and binding path in `KeyboardShortcutsPage.xaml` (styles that SettingsView defines for itself, `PageTitle` and `PageIntro`, are not used because the page is built outside its tree; it has its own); the one host line in `SettingsView.xaml`; that the window's 55 key bindings all bind a command by path, and only `ShowToolCommand` passes a parameter; that every command of the Visual Studio chords exists on the shell (`RefactorCommand` with `OrganizeUsings` is what the editor's menu sends); that with no `keymap.json` no key binding is added, so the smoke test's single Ctrl+Shift+F binding is still single.

Not validated:

- Anything on Windows: pressing a chord in the editor, in Solution Explorer, in a text box and in the terminal (where Ctrl+K, Ctrl+R and Ctrl+M must keep their meaning); the recorder taking focus and every key including Alt and F10; the status-bar line; folding with Ctrl+M, Ctrl+M; comment and uncomment in C#, XAML and SQL.
- Keyboard layouts other than US: the page writes keys as printed on a US keyboard (`Ctrl+\` is the key WPF calls OemPipe), and Ctrl+Alt shortcuts can collide with AltGr characters.
- The menus' shortcut texts are written in `ShellTitleBar.xaml` and do not follow changes; the command palette does, for commands whose palette entry already showed a shortcut.

## Coding agents in the IDE (2026-12-17)

The Agents pane takes ColtonGPT's place. It runs a coding agent's own program in a pseudoconsole tab, hands it the current file, problems or a failed test, and connects Claude Code and Codex to WpfStudio's MCP server. ColtonGPT, its OpenRouter client, its settings page and its tests are removed, and its saved key file is deleted at startup.

Everything here was done in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting=true`. No WPF ran, no pseudoconsole started and no agent's program was installed.

- Ran: `CodingAgentTests` in Core.Tests, 34 passed (the catalog, finding a program on the search path, command lines with `.cmd` shims, placeholders, the token kept off the command line, file references, problem and test prompts, bracketed paste, which lines a selection covers, deleting the retired key file, a settings file that cannot be read kept as `agents.json.bak` before the first save replaces it, the MCP variables given only to Codex, an agent of the user's own or one whose command line names them, one connection file per process and which leftovers are deleted). `McpClientFileTests` in Mcp.Tests, 19 passed (adding WpfStudio to Cursor's `mcp.json` and removing it, keeping everything else, refusing a file that is not JSON).
- Compiled only, with 0 warnings and 0 errors: the application, `WpfStudio.Shell.Tests` and `WpfStudio.App.Tests`. Shell.Tests has new `CodingAgentsViewModelTests` with a fake program: starting, stopping, restarting and closing a session; an agent that is not installed; a hand-over that saves an edited file and types without Enter; problems; typing on one line without bracketed paste; a connected Claude Code session whose token is only in its own process's data-folder file, deleted on exit, and not in its environment; Turn on; settings kept and the old key deleted; closing a solution ending its sessions, also one still starting; a hand-over starting a session in the open solution rather than typing into one in the home folder; a damaged `agents.json` reported in the pane and kept before a change replaces it; closing or switching the solution, or closing WpfStudio, asking first with the number of sessions it ends. `CompositionTests` and `WorkbenchIdTests` cover the registrations, the pane id and a saved layout that still names ColtonGPT. App.Tests shows the pane and its Settings page and writes `agents.png` and `settings-coding-agents.png`. None of these ran.
- Checked by reading: the XAML of the pane, the Settings page, the Problems and Tests menus, the Start page step and the window (resource keys, binding paths, converters, icons, existing styles), and a search for ColtonGPT, Assistant and OpenRouter. The ones left are history in the release notes, this file and CODE-REVIEW.md, and the code that deletes the old key and maps the old pane id.
- Command lines and keys were taken from the vendors' documentation and source on github.com: Claude Code's `--mcp-config` and `winget install Anthropic.ClaudeCode`; Codex's `mcp_servers.<name>.url` and `bearer_token_env_var` in `codex-rs/config/src/mcp_types.rs` and how `-c` parses its value; the install commands of Gemini CLI, GitHub Copilot CLI, Aider and opencode.

Not validated:

- Anything on Windows: the pane, a real agent in a pseudoconsole, the keyboard in its terminal after a hand-over, Ctrl+Shift+A, the context menus of Problems and Tests, the Settings page, and an old layout with the ColtonGPT pane opening with Agents in its place.
- Starting a `.cmd` shim, such as an npm-installed agent, through `cmd.exe /d /s /c` in a pseudoconsole.
- Cursor: its documentation could not be reached, so the program name `cursor-agent` and its reading `~/.cursor/mcp.json` are unconfirmed. Both can be changed under Settings > Agents.
- Whether each agent asks for bracketed paste at its prompt. Without it the first hand-over to a new session waits up to 20 seconds, then types on one line.
- Claude Code's `@file#start-end` reference is documented for its VS Code extension; the command-line program may read only `@file`.
- The questions before closing or switching a solution and before closing WpfStudio, in the real window; and two WpfStudio windows, each with its own connection file, running Claude Code at once.

## Fix all, suppress, and set a rule's severity (2026-12-17)

Ctrl+. offers a code fix that has a fix-all provider again as **Fix all in document**, **in project** and **in solution**, listed after the fix (the quick actions contract has no nesting). The Problems pane's context menu gains **Suppress** (In source, In suppression file), **Set severity** (None, Silent, Suggestion, Warning, Error), **Copy message** and **Open documentation**. `WorkspaceDiagnostic` has a new optional `HelpLink`, and `IWorkspaceRpc` a new `SuppressDiagnosticAsync` after `ApplyCodeActionAsync`.

Done in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting=true`. No WPF code ran: the menu, the change review and the Ctrl+. list were not seen.

- Ran in Workspace.Tests, 31 of 31 passed: `CodeActionFixAllTests` (3: unused usings over a three-file project removed from one document, then from the two files that do not use them for project and solution; the budget running out gives a message naming a smaller scope; refactorings get no fix-all), `DiagnosticSuppressionTests` (18: pragma lines at the line's indentation with CRLF kept; a multi-line span; a last line without a line break; a span inside a multi-line verbatim string; a CS1570 inside a documentation comment, where the pragmas go around the whole comment and the compiled member still has its documentation and no CS1587; suppression-file targets for nested, generic and partial types, a field declared with another, a property accessor and a local function; a test analyzer showing that the written attribute silences one member and not its neighbours; appending to an existing file and refusing a repeat; a problem outside any declaration; a stale span falling back to line and column; a problem after `#line 100` found by its mapped line, with and without a span; a mapped line that two lines of the file share refused rather than guessed), `SuppressionWorkerTests` (2, through the real worker on an MSBuild-loaded project: in source by span and by line only, the help link on a live diagnostic, the suppression file refused for a compiler warning and created for IDE0060, a compiler error refused), and the existing `CodeActionCatalogTests` and `LanguageFeatureWorkerTests.QuickActionsListAndComputeReviewedEdits`.
- Ran in Core.Tests, 22 of 22 passed: `EditorConfigSeverityWriterTests` (a new file with `root = true`; a file without a `[*.cs]` section, with and without a final line break; adding at the end of an existing section rather than the file; updating an existing line in place, once, keeping its key's spelling and spacing; a line in a section for other files left alone; the last applying section changed; CRLF and LF; a UTF-8 byte order mark and non-ASCII text kept; ids and severities outside the list refused; the nearest file chosen, never one above the solution; for a file outside the solution's folder, never the solution's file but a new one in its project's folder or beside it; which problems count as C# rules).
- Compiled only, with 0 warnings and 0 errors: `WpfStudio.App`, `WpfStudio.Shell.Tests` (new `ProblemRuleActionsTests`, 5 tests: a severity creating `.editorconfig` at the solution root through the review and saving it, updating the nearest one in place, a declined review, a XAML problem getting neither action, copy and documentation through the fake desktop service) and `WpfStudio.App.Tests` (unchanged).
- Checked by reading: every binding path, command name, icon name (`Settings`, `Copy`, `Globe`) and style in the new menu items of `ProblemsPane.xaml`; that the submenu commands read `Problems.Selected` rather than a binding to the context menu, which a submenu's popup might not find.

Not validated:

- Anything on Windows: the menu and its enabled state as the selection changes, the change review for these edits, the fix-all entries in the real Ctrl+. list and how long a solution-wide fix-all takes on a large solution.
- The Problems list after a new severity or a new `GlobalSuppressions.cs`: the worker does not reread `.editorconfig` or pick up new files until the workspace reloads, which the status line says (and, for a severity, the review).
- Fix-all for fixers other than unused usings; providers whose fix-all needs Visual Studio services are skipped when they fail, as single fixes are.
- Severity for a true compiler error is written like any other, but the compiler ignores it.

## The Version workflow starts again (2026-12-16)

Every run of **Version** since 2026-12-15 ended before its first step (`startup_failure`), so merges left `Version.props` at 0.1.6; the last run that worked was on 2026-11-24. GitHub stopped it for its trigger, `pull_request_target`. It now uses `pull_request`, and skips pull requests from forks, whose token cannot push. All 64 pull requests merged so far came from this repository.

Checked here: the step's script as the workflow file holds it, wrapped as GitHub wraps `pwsh`, against a local bare repository. No label gave 0.1.7, `version:minor` 0.2.0 and `version:major` 1.0.0; with another merge pushed between clone and push, the push was refused, the second try raised the version and the other merge was kept.

Not checked: the trigger, the condition and the token's right to push, which only GitHub can run. The first merge with this change shows them.

## Type hierarchy and go to base (2026-12-17)

**Code > Type hierarchy** (Ctrl+Alt+F12) shows, in the Search pane, the interfaces and base types of the type at the caret above it and the solution's derived types and implementations below it, with the members that override or implement something at each level, a filter and a count. In XAML it uses the element at the caret, or the `x:Class` type of a root. **Go to base** (Alt+Home) goes from a member to what it overrides or implements, and from a type to its base type.

Everything here was done in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting=true`. No WPF code ran: the tree, its filter box, the menu items and both shortcuts were not seen.

- Ran: `TypeHierarchyTests` in Workspace.Tests, 15 passed. They cover a class chain with abstract, virtual and override members mapped to each level (an override of an override counts at both), derived types each under its own base in name order, interfaces with explicit implementations, an interface with the interfaces extending it and the types implementing it, generic bases shown as constructed (`Repository<Customer>`) with their overrides, records (the members the compiler writes are left out), a partial type asked from any part, a type with no relatives, `object` not searched for subtypes, derived types in another project of the solution and a row asked about again by its id, the limit on derived types, cancellation, go to base from members, accessors, bodies, types and interfaces (two interfaces' members give two targets), the XAML element and `x:Class` lookup, and the filter and summary. `LanguageFeatureWorkerTests.TypeHierarchyAndGoToBaseCrossTheWorker`, 1 passed: the same questions asked of the real worker process over JSON-RPC.
- Compiled only, with 0 warnings and 0 errors: `WpfStudio.App` and `WpfStudio.Shell.Tests`, which has a new `TypeHierarchyShellTests` test: the hierarchy shown in Search, its rows, members and count, the filter, opening a framework row and a source row, a row's own hierarchy, go to base twice up a chain, a type without a base, and another list putting the hierarchy away. It did not run. `WpfStudio.App.Tests` is not changed and was not built.
- Checked by reading: every resource key, style, converter, icon name and binding path in `TypeHierarchyView.xaml` and the lines added to `SearchPane.xaml`, `ShellTitleBar.xaml` and `MainWindow.xaml`; that Alt+Home and Ctrl+Alt+F12 were not bound before.

Not validated:

- Anything on Windows: the tree in the Search pane, its height beside the empty results list, the keyboard in it (Enter, Ctrl+Alt+F12 on a row), the filter, the context menu, the menu items, and whether the editor lets Alt+Home and Ctrl+Alt+F12 through to the window.
- XAML on a real WPF project: the tests resolve `clr-namespace:` types; presentation types such as `Button` go through the same resolver the XAML editor uses, but were not tried here.
- Time on a large solution, such as the hierarchy of a view model base with hundreds of derived types.

## Coding agents work through the IDE (2026-12-17)

The MCP server offers 30 more tools: build, Problems, tests, code analysis, open documents and the debugger, carried to the shell's own commands on the UI thread. A new access level, Build and test, sits between Control and Start programs, is off by default and is off for settings saved before it existed. The new tools take only paths inside the folder of the open solution, also when a link inside it leads elsewhere. A separate setting, Agents may save open documents, off by default, decides whether a tool may write the editor's unsaved edits to disk.

Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran.

- Ran natively: the 12 tests of `McpIdeToolsTests` and `McpServerTests.WhatTheUserDidNotAllowIsNotOffered`, 13 of 13 passed, against a real server over HTTP with a fake IDE behind it. They cover which tools each level offers (an old options object has no Build, and Build needs Control), the refusal of a call above the allowed level, errors first and the cut when a build has many diagnostics, progress and cancellation of a build and a test run, filters and paging of Problems, `analysisComplete`, paths outside the solution, symbol names that match several declarations, a rename plan and its apply, unsaved text, line bounds, and the debugger's breakpoints, start, variables, evaluate and stop. Since review they also cover:
  - The save setting: off by default; with it off and a document unsaved, `build_run`, `tests_run` and `debug_start` are refused and name the document and the setting; `editor_save_all` is refused; `code_format` leaves its file unsaved.
  - A format that could not run fails with the reason.
  - A rename that lists every file with what happened to it when one save fails.
  - A user's breakpoint that keeps its condition, hit count, log message and enabled state when an agent sets it again without them, and that is not removed without `force`.
  - `debug_stop` detaching from an attached process.
  - Links, by file and by folder, that lead out of the solution folder. Without the link check that test fails.
- Compiled only: `AgentIdeShellTests` (the shell's answers with no solution open and before it is ready, the editor's state, selection and unsaved text, Save all, breakpoints set through the debugger reaching the editor and changed only in the fields named, and `debug_start` refusing without writing an unsaved document) and `McpServerControllerTests.BuildingAndTestingStayOffForOldSettingsAndComeBackOnceAllowed`, which also checks that old settings load the save setting off, both in `WpfStudio.Shell.Tests`, which needs Windows. Also `DebuggerReadTests` in `WpfStudio.Runtime.Tests` (4 tests against a scripted adapter): the stack and locals `debug_state` returns are read from the debugger and complete only once every scope has answered, a program that runs on during the read is refused, and members past the first 200 are read by page. The application builds with 0 warnings and 0 errors.
- Checked by reading: the new toggle on the Agents page uses the `Toggle`, `RowName`, `RowNote` and `Divider` styles of the rows beside it, binds to `AllowBuild` on `McpSettingsViewModel`, and is disabled while Control is off, as Start programs is. The same holds for the Agents may save open documents toggle and `AllowSaveDocuments`.

Not validated:

- Everything in `ShellViewModel.AgentTools.cs`, `TestsViewModel.Agents.cs` and `IdeMcpHost.cs` against a real solution. On Windows try first: `build_run` while you type (refused while a document is unsaved and saving is off; with saving on it saves; Output and Problems show it; a second call is refused while it runs), `problems_list` right after an agent edits a closed file, `tests_run` with a failing test, `code_rename` with apply (the change review opens, declining changes nothing, accepting saves the files that were clean only when saving is on), `code_format` on a file while you type in another (that tab comes back to the front; whether keyboard focus follows the tab switch was not checked), and `debug_start`, a breakpoint hit, `debug_variables` on an object and `debug_evaluate`.
- `debug_state` takes the reason for a stop from the pane's status text ("Paused · …"); a change to that text loses the reason without a compile error.
- `problems_list` waits by polling until analysis is idle twice in a row, at most the time asked for; how long that takes on a large solution was not measured.
- `tests_run` and `debug_start` check for unsaved documents and then hand over to the IDE's own run, which saves first. For tests, nothing in between waits, so nothing typed meanwhile can be saved. For `debug_start`, a prompt to install the debugger, if one is shown, lets you type before that save.
- `debug_evaluate` returns no reference for members, and `code_diagnostics` on a closed C# file lists only its compile errors.

## Encoding, line endings and the last free-text boxes (2026-12-17)

The status bar's encoding became a menu button (Reopen with encoding, Save with encoding, from UTF-8, UTF-8 with BOM, UTF-16 LE, UTF-16 BE, Windows-1252 and the file's own), a line endings button was added (CRLF, LF or Mixed; converts as one edit), and the indentation menu can choose spaces or tabs without converting. Saving goes through the existing save; `DocumentState.Encoding` now raises a change, and `DocumentState.EncodingChosen` makes a chosen encoding win over an `.editorconfig` charset. `DocumentStore.ReopenAsync` reads the file again in a chosen encoding. The New task form's command and variable names, Break at function, and an API test's target and capture expression became editable dropdowns with suggestions.

Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran.

- Ran natively: `StatusBarPickerTests` (25) and `SuggestionChoicesTests` (5) in `WpfStudio.Core.Tests`, 30 of 30 passed: detecting and converting CRLF, LF, CR and mixed breaks (50,000 lines included), the encoding list and the file's own encoding added to it, byte order marks with UTF-32 before UTF-16, each of the five encodings round-tripping text through `TextEncoding.Encode` and `TextEncodings.Read`, reading Windows-1252 bytes as UTF-8 reported as not round-tripping, a file's own mark kept on reopen, `DocumentStore.ReopenAsync` leaving the bytes on disk alone and a save in UTF-16 after it, and the task and function name choices with their bounds. `ResponseTargetsTests` in `WpfStudio.Api.Tests`, 5 of 5 passed: paths in document order with each array's first item, each path selecting a value through `JsonPath`, the count and depth bounds, a cut-off body, and header names. `DocumentTests` and `TextEncodingTests` still pass; `TaskFileTests` has 7 failures that expect Windows paths and are not touched by this change.
- Compiled only (need Windows): `StatusBarPickerShellTests` (6) in `WpfStudio.Shell.Tests`: conversion and saving of line endings, the count refreshed only when asked, Reopen with encoding declined and accepted, a UTF-8 reopen of bytes that do not fit, Save with encoding over a `latin1` charset and a plain save after it, Windows-1252 that cannot hold ✓ saving as UTF-8 with BOM, and a declined save leaving the encoding as it was. `TasksViewModelTests.TheNewTaskFormSuggestsCommonCommandsAndTheOnesTheTasksUse`, `ApiClientTests.TargetsSuggestTheLastResponseHeadersOrPathsForTheSubjectWithoutEditingTheRequest` and new assertions in `TestsAndCapturesShowTheirResultsAndCapturedValuesGoToTheEnvironment`. `DebuggerFunctionSuggestionTests` (3) in `WpfStudio.Runtime.Tests`: a search per typed text, none for a picked name, an older answer ignored, a failed search suggesting nothing. The application builds with 0 warnings and 0 errors.
- Checked by reading: `DocumentFormatIndicators.xaml` uses `ToolbarButton` (StudioTheme) and its own converter resource; every binding (`ActiveDocument.State.Encoding`, `ActiveDocument.LineEndingLabel`, `LineEndingToolTip`) names a public member. The new combo boxes bind `Commands`, `VariableNames` (through the ItemsControl's DataContext, as the remove button does), `FunctionNameSuggestions`, `TargetSuggestions` and `ExpressionSuggestions`, all public, and keep the placeholders and automation names of the text boxes they replace.

Not validated:

- Anything on Windows: the two status bar buttons and their menus with the mouse and from the keyboard (Tab to the button, Space, arrows), the line ending label following typing after half a second, and the indentation menu's new section.
- Break at function: the list opening as results arrive while the caret and selection stay where they were, and Enter closing the list first, then adding. This depends on the editable ComboBox template's `PART_EditableTextBox`.
- WPF's editable ComboBox clears its text when the item chosen in it leaves its list. The API rows therefore keep the current target or expression in their lists, and Break at function does not search again for a name picked from its list. A target edited back to the start of another suggestion (by deleting) can still be cleared if a newer response no longer has that suggestion; that was read from the ComboBox source, not seen.
- The variable name box taking focus when Add is clicked (it was a TextBox; `FocusWhenTrue` now focuses an editable ComboBox, which passes focus to its text box).
- Converting the line endings of a very large file in the editor: one edit per changed break inside one undo group.
- By design, not a fault: saving never converts line breaks, but the Code cleanup command (Ctrl+K, Ctrl+E) applies an `.editorconfig` `end_of_line`, so running it on a file converted from the status bar against its `.editorconfig` converts it back.

## Test list (2026-12-16)

**View > Tests** lists the tests of a solution, runs and debugs them, and shows what they did. The language worker finds them by their attributes; `dotnet test` runs them and its results files are read.

- A worker test builds a real xUnit project and compares the tests found in its source with those a run reports: inherited, nested and parameterized tests, a custom `Fact` attribute and an abstract generic base class. Filters, skipped tests, output and stack traces are checked on the same project.
- Shell tests run a real project through the pane's commands: run all, run failed after an unsaved fix, run again, the test at the caret, a build that fails, and cancelling. A test typed a moment before the run is found; without sending the editor's text to the worker first, that check fails.
- `WPFSTUDIO_TEST_TESTS_ONLY=1` with `WpfStudio.App.Tests` shows the pane and the links above tests in a real window and writes `tests-running.png`, `tests-results.png` and `tests-window.png` to `artifacts/screenshots`.
- In the real application, this solution's 2,338 test methods were listed within a second of opening the pane, once the solution was loaded. For the Api, CodeAssist and Core test projects the numbers equal those of `dotnet test --list-tests` (52, 43 and 393). Running the Api project from the pane reported its 121 cases while they ran, 8 s with the build.

- `TestsViewModelTests.ABreakpointInATestIsHit` debugs a real test with netcoredbg: it stops at the breakpoint, again at the assertion that fails, and then the run ends with its result. It passed 25 times in a row and is skipped without the debugger. Its first version expected a single stop, which failed on CI, the first place it ran. A test host the debugger cannot attach to is ended and not left waiting.
- A test that ends the whole test process is not reported as a success. Inherited tests of a partial class, and tests that only one of a project's frameworks has, are found.
- The whole Debug suite was run one project at a time. Without netcoredbg 12 tests fail on this workstation; with it, only the one that sends Ctrl+C through the pseudoconsole. The window test failed at first, because it expected more links in view than fit once the designer had been open.
- The Shell tests of the pane run after the others, because each builds and runs a project; the suite takes about 50 s longer for it. This did not make the suite steadier. Other tests failed now and then in 5 of 26 local runs beside them, in 3 of 14 after the change, and in none of 13 without the new tests. After the change the new tests cannot disturb the others, so these failures have another cause. Six of the ten were in `ProjectXamlAnalysisLifecycleTests` (`LateUncooperativeReplyCannotPublishAndNewScanRemainsSerial` three times, `AnImmediateScanDoesNotRunUnderTheSchedulerLock` twice, `DeletedSourceDirectoryAndOverflowRequireReload` once), the others one each in `TasksViewModelTests`, `UpdatesViewModelTests`, `EditorCompletionTests` and `CodeAssistEditorTests`.
- Two CI runs of this change failed in one such test each: `UiThreadMonitorTests.ABusyUiThreadIsReportedWithWhatKeptItBusy` measured 394 ms where it asks for 400, and `TasksViewModelTests.VariablesComeFromTheHostAndReachTheEnvironment` found its task failed after 148 ms. The second did not come back in 45 runs of its class on a busy machine; the assertion now says the exit code or what kept the program from starting.

Not validated: NUnit and MSTest are covered by hand-written results files and by the names of their attributes, not by real projects; the filter for NUnit fixtures with arguments was only checked for its syntax. Projects for several frameworks are covered by how their tests are found and by a unit test of how their results are merged, not by a run. Tests on .NET Framework and legacy projects were not tried.

## Your own snippets and Surround with (2026-12-17)

Visual Studio `.snippet` files and JSON snippets from `.wpfstudio/snippets` and the data folder's `snippets`, and **Edit > Surround with…** (Alt+Shift+S). Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`; no WPF code ran.

- Ran natively: `UserSnippetTests` in `WpfStudio.Core.Tests`, 17 tests, all passed, beside the 12 existing `CodeSnippetTests`, which still pass. They cover the supported part of the schema (header, literal and object declarations, mirrors, `Editable="false"`, `ClassName()`, unknown markers kept as text, `$$`, another `Delimiter`, `xml` code offered in XAML, Expansion and SurroundsWith), files that are not XML, a DTD (refused), a wrong root, snippets skipped one by one inside a file (another language, no code, Refactoring, SurroundsWith without `$selected$`), the JSON form with comments and trailing commas, loading both folders from disk with a subfolder whose name has a space, the override order (repository, personal, built-in), a duplicate shortcut in one folder, a bad file named with its reason, and the indentation of Surround with: spaces, tabs, a tab measured in columns beside spaces, LF and CRLF, a selection ending at the start of a line, part of a line, blank lines, `#region` at the code's own level, a snippet with `$selected$` inside a line, and dollar signs in the selection kept as text.
- Also ran: the folder watcher of `UserSnippetLibrary`, from a scratch console program outside the repository on Linux: with neither folder present, creating `.wpfstudio`, then `.wpfstudio/snippets`, then a bad file in it led to one line in the report naming that file. That is inotify, not Windows.
- Compiled only (they need Windows): `SnippetSurroundTests` in `WpfStudio.Shell.Tests`, 6 tests: a C# selection wrapped in `if` with the first field selected and one undo step; `for` on a CRLF document with the mirrors following a typed name; a XAML snippet of your own around two elements; the shell's Surround with listing the C# wrappers and taking the caret's line; the XAML message when nothing can be wrapped; and the library reading both folders, not repeating a problem, and reading again when a file arrives (polled up to 20 s). `RequestedSnippetsWrapTheSelection` in `EditorSnippetTests` now runs through the new path and should pass unchanged. The application builds with 0 warnings and 0 errors.
- Checked by reading: the Edit menu item binds `SurroundWithCommand` on the shell and uses no resources; the `KeyBinding` for Alt+Shift+S is the only one on S with Alt+Shift, no top-level menu has S as its access key, and Ctrl+Alt+S was not used because AltGr+S types a letter on some layouts (Polish ś); the palette entries reuse the existing `Command` helper and icons that exist (`Braces`, `Refresh`, `FolderOpen`, `Markup`).

Not validated:

- Nothing of this ran in the real application. On Windows try first: Alt+Shift+S on a C# selection, typing the condition and pressing Tab, Shift+Tab and Enter; the same with nothing selected; Ctrl+Z after it; Alt+Shift+S on two selected XAML elements, and on the root element (the message).
- A real Visual Studio snippet folder (`Documents\Visual Studio 2022\Code Snippets\Visual C#\My Code Snippets`) copied into the personal folder, and Visual Studio's own C# snippets, which use functions this reader does not run.
- The watcher on Windows, on a network drive and when a whole folder is renamed or deleted; and how the first read at start-up, which starts when the first document opens and runs on the thread pool, shows in the start-up time (it should not, and was not measured).
- Whether the editor's selection survives opening the command palette in every case; Surround with relies on it, as Insert snippet's "wraps the selection" already did.

## API client tests, runner, OAuth 2.0, imports and Copy as (2026-12-17)

Checked in a Linux container with the .NET SDK 10.0.405 and `EnableWindowsTargeting`; WPF did not run, so no window of this feature has been seen.

- `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors. The new Shell tests (tests and captures with results beside each row and the captured token in the environment, Copy as in every language with and without credentials, a curl command from the clipboard, a two-iteration run that hands a captured token on and saves JUnit XML, and OAuth, GraphQL and header suggestions kept across a restart) were compiled, not run.
- 121 new tests in `WpfStudio.Api.Tests` pass: JSON paths, each test operator and capture source, the JSON tree's limits, GraphQL bodies, the runner (order, iterations, stop on failure, cancelling, captures handed on, tokens renewed for requests with their own sign-in, JSON and JUnit output), OAuth 2.0 against a loopback server (client credentials, password, authorization code with PKCE, a wrong `state`, a browser that cannot open, a sign-in that times out, refresh), curl in bash, cmd and PowerShell quoting, `.http` import and export, Postman test scripts and v2.1 export, the six Copy as languages, header suggestions, the variable preview, and that OAuth secrets, tokens and captured secrets are protected on disk and absent from every export, that Copy as without credentials leaves typed Authorization, cookie and key headers out in all six languages, and that test results and run reports show a secret variable as its `{{name}}`, also when a long one is cut short. Store safety: a session, history or environments file this build cannot read is set aside under another name, named in the status and not replaced; fields this build does not know survive a load and a save; a captured value or renewed token is written into the collection or environments file as it is on disk now, keeping what another window saved there; a deleted or unreadable collection is not written back; an editor saved after a send keeps the value and token the send stored. Exports: every check and capture the Postman writer emits, turned-off ones included, reads back the same; an `.http` export keeps request names and captures when imported again; the Postman and `.http` exports list what they did not carry over; names such as `jwt`, `auth`, `bearer`, `key` and `signature` look secret. The 31 existing import, security, request and store tests still pass; one `.http` test now expects the request name "Find pet" where it expected "Findpet". All 242 tests in `WpfStudio.Api.Tests` pass.
- Read, not run: every binding path, command, converter and resource key in `ApiClientPane.xaml`, `ApiRequestSections.xaml`, `ApiRunnerView.xaml` and the OAuth part of `ApiStyles.xaml` was checked against the view models and the theme.

Not validated: any of the new UI on screen, including the editable header combo boxes, the Find button on the response and the image preview; real OAuth providers (Entra ID, Auth0, Google) and a real browser sign-in; curl commands copied from real browsers beyond the cases in the tests; files written by VS Code REST Client or Visual Studio, and Postman collections exported by Postman itself, other than the samples in the tests; runs of thousands of requests; the one-second limit on regular expressions in tests and captures, which no test reaches; HAR import, Digest and AWS Signature sign-in, which were not built.

## MCP tools for affected tests, code structure, metrics and build timing (2026-12-18)

Written in a Linux container with the .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: no solution was loaded in the IDE, no language service answered, no timed build was read, and no client other than the test client called the tools.

- `WpfStudio.Mcp`, `WpfStudio.Mcp.Tests`, `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors.
- 17 new tests in `WpfStudio.Mcp.Tests` (`McpAnalysisToolsTests`) pass, through a real server and HTTP client with fakes behind them; with `McpIdeToolsTests` and `McpWorkspaceToolsTests`, 56 pass. They check that every tool the application registers has a unique name, a description and input and output schemas; that `code_fix_all` is the only new tool offered at Control and is not offered without it, and that `tests_affected` with `run` is refused without Build and test; `tests_affected` lists, bounds, joins the Tests pane's file, line and outcome, runs through the Tests pane and is refused with unsaved edits while saving is off; `tests_list` shows and filters traits; `code_type_hierarchy` keeps parents when cut; `code_callers` sorts and bounds; `code_metrics` filters, sorts, bounds, rejects an unknown sort and ranks hotspots at the right level; `code_fix_all` picks the fix-all title for the scope, asks for `title` when several are offered and needs a path for document scope; `build_timing` sorts, rounds, cuts and says when no timed build is kept; `project_dependencies` lists the graph and one project's references and paths; `project_properties` filters by page and redacts the user name and password in an address.
- 4 new tests in `WpfStudio.Shell.Tests` (`AgentAnalysisShellTests`) compile only: the host refuses before the shell is attached; without a workspace the graph is empty and the other tools say so; project properties are read from disk with launch profiles by name only; trait keys tell tests apart.
- Read, not run: `ShellViewModel.AgentAnalysisTools.cs` and `TestsViewModel.AgentImpact.cs` (affected tests are worked out as **Run affected tests** does without selecting or running anything; code metrics, build timing, dependencies and properties are read as their views read them, off the UI thread where those views read off it).

Not validated, for a Windows machine: any tool against a real solution and the real language service; how long `code_metrics` and `project_dependencies` with `checkUse` take on a large solution; `code_fix_all` through the real change review; `tests_affected` with `run` through a real test run; `build_timing` against a real timing report.

## MCP tools that let an agent see a WPF view (2026-12-17)

Written in a Linux container with the .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: no preview was rendered, no application ran under Live XAML, and no client other than the test client called the tools.

- `WpfStudio.Mcp`, `WpfStudio.Mcp.Tests`, `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors.
- 8 new tests in `WpfStudio.Mcp.Tests` (`McpWpfToolsTests`) pass, through a real server and HTTP client with a fake preview and Live XAML behind them: the five tools are offered at the Read level with read-only annotations; a render attaches an `image/png` content block with the bytes it was given, its structured result matches the output schema the tool advertises, and sizing, scenario and mode reach the host; sizes outside 32 to 2,048, paths outside the solution's folder (absolute and `../`), files that are not `.xaml` and missing files are refused before anything renders; an image over the bound is left out with a note; a view that fails to render is a result with its errors, not a tool error; a host failure reaches the model as its sentence; XAML diagnostics are filtered to XAML files, categorised, paged and confined, and one file is analysed through the same host as `code_diagnostics`; each `live_` tool answers "no app is running under Live XAML" with how to start one; the tree is bounded by depth and count, drills in by `root`, finds by `search`, leaves template parts out of the logical tree, and says when the app is paused or the tree was cut; properties leave defaults out, put bound ones first, clip long values and explain failing bindings; binding failures list active ones first and hide resolved ones unless asked.
- 4 new tests in `WpfStudio.Shell.Tests` (`InspectionViewModelTests.Agents.cs`) compile only: no app reads as none; a fresh tree is read as Refresh does; an element is read at the pane's revision without changing the user's selection or its properties; a paused app keeps its last tree and refuses element reads; traces and an incomplete scan reach the tools.
- Read, not run: `IdeWpfMcpHost` (which thread each call is on: Live XAML calls go to the UI thread through `IUiDispatcher`, the render's disk read, assembly lookup, scenario file and preview call stay off it; cancellation passes through; the agent's preview process is separate from the designer's, stopped after five idle minutes and disposed with the application) and `ShellViewModel.WpfAgentTools.cs` (the owning project is chosen as the designer chooses it).

Not validated, for a Windows machine: a real render through the preview host, in source and compiled mode, with a scenario, and how long the first one takes; that a coding agent (Claude Code) shows the attached image to the model; the five-minute stop of the agent's preview process and a render right after it; the `live_` tools against a real application under Live XAML, while the user selects and edits in the pane, while it auto-refreshes, and while it is paused in the debugger; how large real trees and property lists come out against the bounds.

## Errors in files that are not open (2026-12-16)

Problems now lists the C# compiler errors an edit causes in closed files, in the edited project and in the projects that depend on it. The worker compiles a project again when its text changes, and the projects that depend on it when they can see the change; `DeclarationVisibility` decides that.

- Worker tests load three real projects through MSBuild: renaming a method reports its caller in a closed file and the one in the dependent project, and closing the file without saving takes both back; an edit inside a method, or of a private member, leaves the dependent project alone; renaming an element in XAML reports the code-behind that used it, and a page that is being typed does not; a file changed on disk is checked; a refreshed project model keeps what was known and checks it again.
- Shell tests check that an error is listed once while its file is closed, built, opened from Problems and closed again, and that closing the solution forgets it.
- In the real application, on two small projects, the two callers of a renamed method were listed 3.1 s and 3.7 s after the edit and gone 3.7 s after it was undone. Read through UI Automation; the window could not be captured that day, so the new status text in Problems has not been looked at.

**Cost**, on the Ryzen 9 5900X (24 logical processors). Each time a public method of a shared project is renamed by hand, which is the most expensive kind of edit:

| | This solution | Generated solution |
|---|---|---|
| Projects checked | 27 of 47 | 151 of 151 (about 446,000 lines) |
| All checked, after a quiet spell | 6.4 s | 8.4 s to 10.5 s |
| All checked, straight after another such edit | not measured with the final pauses | 13.6 s to 15.7 s |
| Processor time in the worker | 21 s to 36 s | 107 s to 140 s |
| An edit of a comment or a method body | 1 project, 0.6 s | 1 project, 0.5 s |

The times include the pause of 1.5 s after the last edit. After a round the worker rests for as long as the round took, 10 s at most, so continued edits to a shared project keep it busy no more than about half the time.

- Completion in this solution while projects are checked: median 25 ms to 27 ms, 95% within 40 ms to 55 ms, worst 243 ms. Without a check: median 24 ms to 26 ms, 95% within 32 ms to 34 ms, worst 55 ms.
- **Ctrl+.** on a caller the edit broke, asked for just after the check of 27 projects began: 1.5 s to 1.6 s, and 3.5 s to 3.7 s the first time, against 1.1 s to 1.4 s and 3.1 s without a check. Before the check held back its next project for such a request it was 1.8 s to 2.0 s and 4.4 s to 4.5 s. The same three actions were found each time.
- The worker's private memory in this solution grew from 711 MB to 1,564 MB over the first seven such edits and stayed there for the next five, because the compilations of the dependent projects stay loaded.

The new worker tests made `CodeActionCatalogTests` fail in 3 of 13 runs of the suite: they start `dotnet restore` and workers while those tests first load Roslyn's providers, which then took longer than the 8 seconds an editor waits. These tests ask which actions there are, not how fast they come, so all but the one about that limit now allow two minutes.

Not validated: a machine with few processors; a solution whose compilations do not all fit in memory; multi-targeted projects, whose errors are listed once by construction only; warnings and analyzer rules in closed files, which are not reported at all.

## XAML Hot Reload (2026-12-17)

While an app started with **Run with XAML inspection** or **Debug with XAML inspection** is running, XAML edits are compared with the text the app was built from. Property values that can be set live go through the existing temporary property edit to every running instance. Other changes are listed as needing a restart. The comparison is in `WpfStudio.Core/Wpf/HotReload`. Live XAML subscribes to the shell through `DocumentState.ContentChanged` on open `.xaml` documents, which it follows through `Documents.CollectionChanged`, and through `DocumentSavedMessage`. It subscribes only while a session is connected and the toggle is on.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. It was compiled there with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not the inspection agent, and not the Shell or App suites.

| Check | Result |
| --- | --- |
| `WpfStudio.Core`, `WpfStudio.App` | 0 warnings, 0 errors |
| `WpfStudio.Core.Tests`, `WpfStudio.Shell.Tests`, `WpfStudio.App.Tests` | Compile with 0 warnings, 0 errors |
| `XamlHotReloadDiffTests` and `XamlHotReloadDocumentTests` in the Core suite, natively on Linux | 31 of 31 passed: a changed value, an added and a removed attribute, a sibling inserted before an element, named elements moved, attached properties, plain-text and object property elements, namespace prefixes, design-time attributes ignored, markup extensions and `{}` escapes, `{x:Null}`, malformed text, edits inside styles, templates and resources, events and `x:` directives, text content, and a 5,000-line file in which one value changes, checked by the work counted (under 120,000 steps), not by time. Also: a value set back is reset only if it was applied, removing a launch attribute needs a restart while removing one Hot Reload added resets it, and an element is found from a line and column with its type and name checked |
| New Shell cases, in `InspectionHotReloadTests` against a fake inspection session | Compiled, not run: a saved value applied to every instance and reset when undone; an edit applied after the pause with no fixed sleep; a structural change asking for a restart, and the restart; a rejected value reported and tried again; a value one instance takes and another refuses, kept for the one that took it and restored there when undone; a change whose outcome the app leaves unknown, asked about again under its own operation id, never resent, kept for Check edit outcome and restored when undone, and one the app confirms on asking, counted as applied; files watched only during a session and while the toggle is on; the status when no build sources were captured; a file saved before Live XAML saw it |
| Existing real-app smoke test that edits and saves the inspected XAML | Now turns XAML Hot Reload off first, so that it keeps testing what it tested; not run |

Checked by reading: the bindings in the Live XAML chip, the **Debug** menu item and `XamlHotReloadSettings.xaml` name public members of their DataContext; the styles the settings row is based on (`Card`, `SectionLabel`, `Caption`) are defined in `StudioTheme.xaml`; the setting is read and written with the other Debugging settings and defaults to on, so an older settings file keeps it on; nothing is created or subscribed at startup beyond one property-changed handler.

Not validated, and to be checked on Windows: any of it on screen; values reaching a real running app through the inspection agent, including attached properties, `{x:Null}` and many instances; the pause of about 400 ms while typing; **Restart app** for a run and for a debug session; the Output lines; a file edited while **Verify source on build** is off, which shows a message and applies nothing; classless resource dictionaries and elements without source information, which are not mapped; and both themes.

## Dropdowns and checks wherever the valid values are known (2026-12-17)

A second pass over the editable boxes after the structured inputs of 2026-11-17. Every editable `TextBox`, editable `ComboBox` and text prompt under `src/` outside the areas other changes were working on (the API client, the assistant and agents, MCP, the settings page, Solution Explorer, building and launching) was listed and asked two questions: are the valid values known when the value is typed, and what happens when a wrong one is typed. Where a list exists and a wrong value was possible, the box now offers the list and still takes typing, or says what is wrong beside it while it is typed:

| Input | Before | Now |
| --- | --- | --- |
| Property value in the designer and in Live XAML | Text for every type | An editable dropdown for a bool or nullable bool, an enumeration (its names, sent by the preview host or the inspection agent in a new optional field: 128 names and 4,096 characters at most, so `Key` is left to typing), a colour or brush (the named colours, with a swatch), and font weight, style and stretch; other types keep the text box. Validating and applying are unchanged, and **Null** stays separate from empty text |
| Designer, Compiled mode: view type and application resources | Text | Editable dropdowns of the project's views by `x:Class` and its application XAML by project-relative path, from the WPF index, read again when either list is opened |
| Designer artboard width and height | Text bound to a number | Number boxes from 32 to 4096, the range the preview host accepts |
| SQL Server connection: server | Text | Editable dropdown: saved connections' servers, `localhost`, `.\SQLEXPRESS`, `(localdb)\MSSQLLocalDB` and this user's LocalDB instances from `SqlLocalDB info` (run once, off the UI thread, when the list is first opened, 5 s limit, a missing tool gives no instances) |
| SQL Server connection: database | Text | Editable dropdown that lists the server's databases when it is opened: off the UI thread, once per server and sign-in, cancelled when either changes or the pane closes, given up after 10 s; loading and failures, with their reason, show under the box |
| Git: new branch name | Text; Git refused a bad name afterwards | Git's `check-ref-format` rules and the existing local branches (a repeat, or a name nested under one) checked as it is typed, the reason under the box, **Create** offered only for a name Git takes |
| New task: working folder | Text | Editable dropdown: `${workspaceFolder}`, `${projectDir}`, `${fileDirname}` and each project's folder written from `${workspaceFolder}`; tasks.json is written as before |
| New WPF item: name | Text; refused when previewed | The same rule, said under the box while typed (space, leading digit, other characters, C# keyword), with the name without spaces suggested |
| Profiler: more providers | Text in `dotnet-trace` syntax | A checklist of eight well-known providers with a level each, over the text box, which stays what is recorded; checking one edits the text and typing a listed one checks it. The runtime, counter and activity providers every recording has are left out, since naming one again is refused |
| DevOps: pipeline refresh interval | Text, refused on save outside 0 to 3600 | A number box from 0 to 3600, step 5 |

Left as they were, with the reason: the debugger's process ID box (attach by ID is still needed, it is bound to a number and selects the process in the list; the number box lives in the App and the pane in Runtime); DevOps hidden work item states and a pull request's linked work items (the workbench does not hold the project's states or a list of the user's items to offer without new queries); the Packages pane (projects, sources and versions are already lists, and the package ID is checked before `dotnet add` runs); search boxes, filters, names, messages, commit text, SQL, task commands and arguments, the branch template, and the prompts that ask for a new name, which are free text.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. It was compiled there with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not a changed view, and not the Shell, Database, Preview or Inspection suites.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.PreviewHost` (net10.0-windows and net48) and `WpfStudio.Inspection.Agent` | 0 warnings, 0 errors |
| Test projects changed or affected: Core, Shell, Database, Preview, Inspection | Compile with 0 warnings, 0 errors |
| `StructuredInputTests` in the Core suite, natively on Linux | 58 of 58 passed: Git's branch name rules and their reasons, the editable dropdown dropping the empty text a ComboBox writes while its list is replaced, task working folders, the compiled-mode lists from an index, property values for WPF types and nullable types from .NET and .NET Framework, the server list and `SqlLocalDB info` output, the provider text edited entry by entry with typed keywords and arguments kept and every checklist entry read back the same way, provider levels read as the profiler reads them, and new item names |
| `ScaffoldingTests` and `ScaffoldingRegressionTests`, natively on Linux, because the name check moved | 6 passed; the 7 others build scaffolded Windows projects with `dotnet` and fail here with NETSDK1100, as in earlier entries |
| New Shell and Database cases | Compiled, not run: the Tasks form's working folders, the profiler checklist editing and following the text, and the connection form's server list, database list once per server and sign-in, a failure's reason, no attempt without a SQL login, and a list read for another server not shown |

Checked by reading: each new binding names a public member of its DataContext and read-only sources are bound one way; `Presence`, `BooleanToVisibility`, `DesignerBoolVisibility`, `CodeFont`, `DangerBrush`, `StrongBorderBrush` and the new `ColorChoice` template exist; the Database pane uses no App resource it did not use before, since its view test builds it without the App's resources; the editable ComboBox template gained a placeholder trigger for an empty, unfocused editable combo, in the shared template, so both themes get it.

Not validated, and to be checked on Windows: every changed control as drawn and with the keyboard (arrows, type-ahead, Enter, Esc, typing past the list); that the property dropdown keeps the typed text and caret while the inspection refreshes, and that choosing an item applies nothing until **Try value**; the colour swatches; the compiled-mode lists on a real project; the server list with LocalDB installed and without it; the database list against a real server, a wrong password and an unreachable host (the 10 s limit); the Microsoft.Data.SqlClient keyword `0x1` and the logging keyword `0x4` actually producing events; the DevOps number box bound to the setting's text; both themes; and the Shell and Database suites.

## Test run setup, single test cases and Microsoft.Testing.Platform (2026-12-18)

**Run setup** in the Tests pane sets a `.runsettings` file, environment variables, a configuration, a framework and extra arguments for every test run of the solution; a case row of a parameterized test can be run or debugged alone; test projects on Microsoft.Testing.Platform are marked and run as their own application.

How a run is built, in `src/WpfStudio.Workspace/Testing/BuildService.Tests.cs` and `BuildService.TestRunSetup.cs`: VSTest projects run `dotnet test` with `--framework`, `--settings` and the extra arguments added; the filter is written with MSBuild's escapes (`%2C`, `%3B`, `%22`, `%25`), because `dotnet test` hands it to MSBuild as a property, where a comma or semicolon splits it. Microsoft.Testing.Platform projects (found from the project file, its `Directory.Build.props`/`.targets`/`Directory.Packages.props` and `global.json`, then confirmed with `dotnet msbuild -getProperty`) run as `dotnet <app>.dll --results-directory … --report-trx` (or `--report-xunit-trx` for xUnit.net v3) once per target framework, because the .NET 10 SDK refuses them in `dotnet test`'s VSTest mode. Variables go into the process environment only; the echoed command lists their names, and their values (six characters or more) are replaced by `•••` in Output. A case filter uses the name the framework gives the case: xUnit `DisplayName`, NUnit `FullyQualifiedName` with its arguments, MSTest `Name`.

**This entry was not produced on the Windows workstation the rest of this record describes.** It was written and checked in a Linux container with no Windows machine and no Wine, with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not the Tests pane, and not the Shell or App suites.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Workspace`, `WpfStudio.Shell.Tests`, `WpfStudio.Workspace.Tests` | 0 warnings, 0 errors |
| New Workspace classes `TestRunSetupInvocationTests`, `TestRunSetupProjectTests`, `TestCaseSelectionTests` (with `TestRunSetupSamples`), natively on Linux | 133 of 133 passed; with `TestRunReadingTests` 161 of 161 |
| The same classes with the filter's MSBuild escaping and the hiding of values in Output removed | 2 failed, as they should |
| Whole Workspace suite | 71 failed, 1591 passed, 1 skipped: the same 71 integration tests that fail on Linux without this change, none of them about tests |
| By hand, real projects: xUnit 2.9.3, NUnit 4.6.1, MSTest 4.5.3 (VSTest), MSTest 4.5.3 with `EnableMSTestRunner`, xUnit.net v3 4.0.4 with `UseMicrosoftTestingPlatformRunner`, xUnit.net v3 on its native runner | Through `BuildService.RunTestsAsync`: the MSTest runner and xUnit.net v3 projects were found to use the platform and ran with results read (8 and 9 results); single cases `Many (2)`, `("a,b")`, `("x(y)")` ran exactly one case on every framework; a variable reached the test process; the native xUnit.net v3 project said how to switch on the platform runner and started nothing. Names with `( ) & \| = ! ~ \`, a comma, a semicolon and a space ran one case each through `dotnet test`; a name with a quote after a backslash cannot be passed and runs the whole test, as the status says |
| New Shell cases `TestRunSetupViewModelTests` (5) and `TestCaseRowTests` (1) | Compiled, not run |

Checked by reading: every binding in `TestRunSetupView.xaml` and the pane's new button, dot, context menu items and platform note names a public member; the form is built only when the run setup is first opened (its host is collapsed until then).

Not validated, and to be checked on Windows: the form as drawn in both themes and at narrow widths, and with the keyboard; the settings dropdown's search on a large solution; **Browse…** and its file dialog; Windows data protection of saved values, and a setup saved under another account; debugging one case and a Microsoft.Testing.Platform project with the debugger attached; a solution run under a `global.json` that asks for the platform runner; coverage and live progress, which Microsoft.Testing.Platform projects run without; and the Shell suite.

## Affected tests, test traits and grouping (2026-12-17)

**Run affected tests** asks the language worker which tests the changed files can affect and runs only those; the Tests pane groups tests by project, namespace, class, trait, outcome or duration, shows traits, and narrows the list with **Failed**, **Not run** and **Slow** chips and a trait picker.

How a test is chosen, in `src/WpfStudio.Workspace/Testing/AffectedTests.cs`: a test in a changed file is affected. A change that is not C# source the loaded solution holds (XAML, a resource, the project file, a deleted or excluded file, a file that declares no type such as global usings, a `.props` or `.targets` file, such as `Directory.Build.props` or `Directory.Packages.props`, which also counts for every project in its folder and below) is a change to its project, found by the innermost project folder the file is in, and affects every test of each test project that depends on it, directly or through others. Files under a project's `bin` or `obj`, Markdown in a project, and files outside every project are ignored. A C# change is narrowed by use: the types it declares are changed, then every type in the dependent projects whose declaration names a changed type, or a member of one (so that extension method calls and `using static` count), or an alias of one or of a type made from one (`using Sut = Shop.Cart`, `global using Carts = List<Shop.Cart>`, in any file of the project), until no more are found; a test is affected when its own method uses a reached type, or when its class does anywhere outside its tests (a field, a helper, its constructor, its base class). Uses are confirmed with the semantic model, which is only asked for files that contain one of the names. The search reads at most 4,000 source files in all, counting each round; past that it gives up narrowing and every test of each dependent test project is affected, and the pane says so. Nothing is built for it, and it is cancelled with the run.

The changes, in `TestsViewModel.Affected.cs`: by default, the files saved in WpfStudio since **Run all** or **Run affected** last ran to the end (no cancellation, results from every project), each with a save number so that a save during the run is kept; before the first such run in a session, and with **Since the last commit**, the files `git status --porcelain=v1 -z --untracked-files=all` reports, both names of a rename included. Unsaved edits are saved by the run before the changes are read, as every run already did.

**This entry was not produced on the Windows workstation the rest of this record describes.** It was written and checked in a Linux container with no Windows machine and no Wine, with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not the Tests pane, and not the Shell or App suites.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Workspace`, `WpfStudio.Contracts` | 0 warnings, 0 errors |
| `WpfStudio.Workspace.Tests`, `WpfStudio.Shell.Tests` | Compile with 0 warnings, 0 errors |
| `AffectedTestsTests` (10) and `TestTraitsTests` (5) in the Workspace suite, natively on Linux | 15 of 15 passed: a changed test file; a referenced project's change reaching a test through its own body, a helper class, a pattern and an extension method, and a field reaching every test of its class; an unreferenced project, a file outside every project and a build output (nothing); a project reached only through another; the budget hit; a deleted file; XAML, a resource, a project file and a `Directory.Build.props`; global usings; uses through a local alias, a global alias in another file, an alias of `List<Cart>` and `using static`; `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props` and any other `.targets` beside a project reaching a test project in a folder below it that references nothing. Traits of xUnit (method, class and inherited class), NUnit (Category, a project's own category attribute, Property) and MSTest (TestCategory, TestProperty, Priority); trait filters for each framework, `null` for an MSTest TestProperty; escaping of `( ) & \| = ! ~ \` in trait names, values and class names |
| `TestRunIntegrationTests` in the Workspace suite, natively on Linux | 2 of 2 passed, one of them extended: a real multi-targeted xUnit project's trait and its affected tests come through the language worker |
| New Shell case `AffectedTestsViewModelTests` | Compiled, not run: Run affected before any run outside a repository, after Run all, and after an unsaved change to a referenced library (only the test that uses the changed type runs); grouping by trait and outcome, the trait picker, and back to projects |

Checked by reading: every binding in the pane's new row and template names a public member (`GroupBy`, `Groupings`, `TraitChoices`, `SelectedTrait`, `HasTraits`, `Baseline`, `Baselines`, `RunsAffectedAfterBuild`, `AffectedSummary`, `AffectedDetail`, `NotRunOnly`, `SlowOnly`, `RunAffectedCommand`, `TestNode.Context`, `TestNode.TraitText`); read-only sources are bound to `TextBlock.Text` and `ToolTip` only; `ToolbarCombo`, `ToolbarToggle`, `QuietButton`, `BooleanToVisibility`, `Presence`, `SubtleBrush` and `AccentBrush` exist; the icons `Diff` and `Clock` exist; the menu item, palette entry and `KeyBinding` name `Tests.RunAffectedCommand`, which the shell exposes as `Tests`.

Not validated, and to be checked on Windows: the pane's new row as drawn in both themes and at narrow widths; the trait picker keeping its choice while the list is read again; grouping by trait, where a test with several traits is listed under its first one only (or the picked one), because one row shown twice in a `TreeView` would fight over its selection; Ctrl+Alt+T on keyboard layouts where it is AltGr+T; run after each successful build, which builds the affected projects again before running them; the time the search takes on a large solution whose compilations are not loaded yet; Git's changes on a real repository with renames and deletions; whether xUnit, NUnit and MSTest adapters filter by the trait terms written here (a trait group also runs its tests by name, so a filter that matched nothing would not lose a test); and the Shell suite.

## Editor navigation, postfix templates and XAML Grid edits (2026-12-16)

Chosen by comparing what Rider 2024.3 offers with what WpfStudio had. Only Rider's menus and messages were read, to learn what its features do; its code was not decompiled, and everything here was written for this project.

- Unit tests cover the postfix templates, the steps of extend selection in C#, XAML and plain text, file structure, edit history, stack trace parsing, and the Grid, alias and import edits.
- `WPFSTUDIO_TEST_EDITOR_ONLY=1` with `WpfStudio.App.Tests` goes through them in a real window with a real worker and writes `completion-postfix.png`, `editor-marker-bar.png` and `file-structure.png` to `artifacts/screenshots`.
- The XAML checks ran over the 91 XAML files in this repository and reported two unused aliases, both real, and nothing else.

Roslyn already offered a few of the same templates after a dot (`for`, `forr`). Where both exist only WpfStudio's is listed, because its names can be tabbed through. Turning postfix templates off brings Roslyn's back.

## Change signature and three everyday C# refactorings (2026-12-17)

**Code > Change signature…** (Ctrl+F6) reorders, removes, renames and adds parameters of a C# method, constructor, indexer, delegate or local function, and changes its declarations, overrides, implementations, calls, `<param>` tags and crefs across the solution. Introduce parameter, expression or block body, and Invert if sit beside it in the Code menu and the editor's Refactor menu.

**Where this was checked.** A Linux container with .NET SDK 10.0.405, building with `EnableWindowsTargeting=true`. No WPF code ran: nothing here was seen on screen.

- `WpfStudio.Workspace` built with 0 warnings and 0 errors, and `WpfStudio.Workspace.Tests` ran `ChangeSignatureTests` (25) and `BodyRefactoringTests` (46): 71 passed, none failed. They run the real Roslyn workspace over in-memory projects: reorder with positional, named, `params` and extension calls in both forms, a hierarchy of interface, base and overrides, a delegate with its invocations, removal refused while the body still reads the parameter, new parameters with a call-site value or a default, named arguments after a gap, `<param>` tags, crefs and `nameof`, generic methods, local functions and indexers, named arguments to an implementation that names its parameters the other way round, delegate calls in a file that never names the delegate (through `var`, a factory, a lambda's parameter and another type's field), and the refusals (records and primary constructors, unchanged lists, reserved, duplicate and missing names, a new or renamed parameter taking a name the body already uses, bad types, a new parameter with no value). For the companions: expression and block bodies of methods, constructors, accessors, properties and local functions; Invert if in its else, early return and continue forms with comparisons, `&&`, `||`, `and`/`or`/`not` patterns, conditional and assignment conditions, and user-defined and tuple equality negated; Introduce parameter with values worked out per call, and its refusals (an argument that would be computed twice, a call whose other arguments do something first, a name that means something else at the call, a parameter the body changes, a name the body already reads).
- `WpfStudio.Core.Tests` built with 0 warnings and 0 errors, and `SignatureTextTests` ran: 32 passed, none failed (names, types, the preview line and suggested names).
- `WpfStudio.App` built with 0 warnings and 0 errors.
- `WpfStudio.Shell.Tests` built with 0 warnings and 0 errors. Its 5 new cases in `ChangeSignatureFormTests` were compiled, not run.
- `WpfStudio.App.Tests` built with 0 warnings and 0 errors. The smoke test step that opens the overlay, adds a parameter and writes `change-signature.png` was compiled, not run.
- The XAML of the overlay, the menus and the key binding was checked by reading: resource keys, binding paths, converters and icons.

Not validated, and to be checked on Windows: the overlay as drawn and with the keyboard (Alt+Up and Alt+Down, Esc, the type list); Ctrl+F6 in the real window; the review and apply flow end to end through the worker; a real MSBuild solution with several projects; linked files; XAML event handlers named in markup (only warned about); and how long finding every call takes in a large solution.

## Files and projects in Solution Explorer (2026-12-17)

Solution Explorer adds, renames, deletes, cuts, copies, pastes, duplicates and drags files and folders, edits project references, and adds projects to the solution or removes them.

**Where this was checked.** A Linux container with .NET SDK 10.0.405, building with `EnableWindowsTargeting=true`. No WPF code ran: nothing here was seen on screen.

- `WpfStudio.App` built with 0 warnings and 0 errors.
- `WpfStudio.Core.Tests` built with 0 warnings and 0 errors, and the cases for this change ran: `FileTransferTests`, `ProjectCommandTests`, `FileMoveTests`, `ItemNameTests`, `ProjectItemEditTests`, `ProjectScopeTests` and the undo depth case in `WorkspaceEditUndoTests`, 129 passed, none failed. They cover file names and type names, the containment check of every write, renames with companion files, refusing to overwrite and the "keep both" names, folder copies that skip `bin` and `obj`, undoing completed steps when one fails, removing a half-made folder when a copy fails part way, putting a transfer back after a later step fails, knowing which files arrive before anything moves, which items are a project's own and which are linked from outside its folder, case-only renames, the questions a delete asks, project file item edits, `dotnet new list` parsing, the `dotnet` command lines, and project reference circles.
- `WpfStudio.Shell.Tests` built with 0 warnings and 0 errors. Its 16 new cases were compiled, not run: 14 in `SolutionExplorerFileOperationsTests`, one in `ExplorerProjectFileSaveTests` and one in `ExplorerFollowMovesTests`. Beyond the everyday commands they cover a linked file that can only be removed from its project, a delete the Recycle Bin refuses or stops part way through, a rename or move whose project file cannot be read, is declined or cannot be saved (the files, tabs, copies and type rename are put back), a project file buffer put back when saving fails, a tab that keeps its unsaved text when its moved file cannot be opened, and `dotnet` waiting for an unsaved solution file.
- The XAML of the context menu, the key bindings and the form overlay was checked by reading: resource keys, binding paths, converters and icons.

Not validated: moving to the Recycle Bin (including Windows stopping part way), drag and drop, the form overlay, a type rename through the language worker, `dotnet new` and `dotnet sln` against a real solution (newer SDKs may rewrite the layout of a `.sln` they change), the `x:Class` offer, and open tabs following a moved file.

## Visualisers for debugger values (2026-12-17)

Strings, arrays and collections in Locals, Watches and the Immediate tab get a **View** button that shows them whole: a string as text, JSON or XML, a collection as a table read 100 items at a time.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. It was compiled there with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not the Debugger pane, not the overlay, and no debugging session with netcoredbg.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, which builds `WpfStudio.Runtime` and `WpfStudio.Core` | 0 warnings, 0 errors |
| `WpfStudio.Core.Tests`, `WpfStudio.Shell.Tests`, `WpfStudio.Runtime.Tests` (Runtime now references Core) | Compile with 0 warnings, 0 errors |
| `DebugVisualiserTextTests` and `DebugVisualiserTableTests` in the Core suite, natively on Linux | 117 of 117 passed: regular, verbatim and raw literals with every escape and a value cut short, C# literals written back, JSON and XML detection, layout and error positions, a document type not expanded, which rows get which visualiser, arrays, `List<T>`, a million-item list read 200 items deep, a wrapping `Queue<T>`, `Dictionary` and `HashSet` free slots skipped, a dictionary whose first hundred slots were all removed still read as keys and values, a `HashSet<T>` of objects with their members as columns, members named `Value` and `Index` shown as themselves, `ObservableCollection<T>` through the list it wraps, a LINQ iterator refused, column rules, sorting, tab-separated and CSV text with the formula guard. Breaking the queue wrap, the free-slot check, the `\n` escape or the formula guard made them fail, and without the fixes for those three cases all three failed |
| `DebugVisualiserViewModelTests` in the Shell suite (11 cases) | Compiled, not run in the suite. Ten of them, all but the one that builds the whole shell, were also compiled into a scratch net10.0 test project outside the repository with the three view models, and passed there (10 of 10); with the table taking its columns from an empty first page, the set test failed; with the overlay's close on expiry, the formula guard or the `\n` escape broken, three failed |

What netcoredbg does was read from its source (Samsung/netcoredbg, `src/debugger/variables.cpp`, `valueprint.cpp`, `evaluator.cpp`, `vscodeprotocol.cpp`), not observed: it prints the whole string in `variables` and `evaluate` answers, escaping only `\"`, `\\`, `\0`, `\a`, `\b`, `\f`, `\n`, `\r`, `\t` and `\v`; it ignores the `evaluate` context and does not advertise `supportsClipboardContext`; it sends `evaluateName`; and it lists an object's fields (private ones included, compiler-generated ones left out), then its properties, then "Static members", with no debugger type proxies and no Results View. So the table reads `_items` and `_size`, `_entries`, `_array` and `_head` rather than an enumerator, and the evaluate-again path for a cut string is there for other adapters.

Checked by reading: the one added line in `DebuggerPane.xaml` uses `DebuggerShownWhenTrue` from the pane and `QuietButton` as a `DynamicResource`, so the pane still loads without the App's resources; the overlay's `OverlayCard`, `Caption`, `IconButton`, `QuietButton`, `BooleanToVisibility`, `CodeFont`, the brushes it names and the `Close`, `Search`, `Copy`, `Save` and `Eye` glyphs exist; every binding names a public member of its DataContext and read-only sources are bound one way; the overlay host in `MainWindow.xaml` is collapsed until opened, so the overlay, its editor and its grid are not built at startup.

Not validated, and to be checked on Windows: the View button in all three trees, as drawn and clicked; the overlay as drawn in both themes, Esc, focus returning to the tree, Ctrl+F and the Find button, word wrap and line numbers in the editor, JSON and XML colouring; very long single-line strings in the editor; the grid's columns, sorting arrows and double-click; Save as and Export CSV through the real dialog; a real netcoredbg session with a `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `ObservableCollection<T>`, an array of objects and a long string, and the overlay closing on F5, F10 and Stop; and the Shell suite.

## Symbol directories for the designer (2026-12-16)

**Settings > Symbol directories** is a new settings page with a list of folders, saved in `settings.json`. The XAML designer's preview searches them for assemblies that the build output, the staged packages and references, and the HintPath folders do not have. They are searched last and in the order listed, a render names each library it took from one, and a change to the list, to a DLL in a listed folder or to a satellite in one of its culture subfolders replaces the preview process. The command palette opens the page as **Symbol directories settings**. See [Symbol directories](docs/xaml-preview-dependencies.md#symbol-directories).

"Symbols" here are assemblies and the types in them, not PDB files. The debugger's adapter takes no symbol search path, and Live XAML reads the PDB beside each assembly WpfStudio built, so neither uses the list. Completion and diagnostics in the editor still come from the project's references.

**Where this was checked.** On CI's `windows-latest` (run 49815685753 on `82441e0`): an AMD EPYC 9V45 with 4 logical processors, Windows Server 2025 10.0.26100, .NET SDK 10.0.405. The build had 0 warnings and 0 errors and every suite passed. The log gives a count for each suite and not the name of each test, so the new cases are accounted for by the difference from the run on `main` just before (49804225240 on `0ba7fe5`), which is the number added in every suite.

| Suite | On `main` | With this change | What was added |
| --- | --- | --- | --- |
| `WpfStudio.Core.Tests` | 674 of 674 | 685 of 685 | 11 cases in `SymbolDirectoryTests`: which paths are accepted and why the others are refused, order, repeats, the limit of 32, and the settings file with and without the new entry |
| `WpfStudio.Runtime.Tests` | 125 of 125 | 128 of 128 | 3 cases in `PreviewDependencyCatalogTests`: which listed folders are searched and in what order, that their DLLs are watched and not staged, and that the fingerprint follows a rebuilt DLL, an added one, a rebuilt satellite in a culture subfolder, the order of the list and a folder that appears |
| `WpfStudio.Shell.Tests` | 1,062 of 1,062 | 1,077 of 1,077 | 10 cases in `SymbolDirectorySettingsTests` (adding through the folder picker, the refusals and their messages, moving and removing, folders that are gone, the settings file, the shell restoring and saving the list, the page looking for the folders when it is shown, and the command palette) and 5 designer cases (a render carries the list in order, a paused preview is marked stale, a live one renders again, a closed designer does not, and the shell's designer uses the list from Settings) |
| `WpfStudio.Preview.Tests` | 329 of 329 | 331 of 331 | 2 cases against the real preview host, for a .NET project. A control whose library is missing from the build output fails with a diagnostic that names Settings > Symbol directories, renders once the folder is listed, in a new process, and says on that render and the next which library came from the folder. A copy in the build output wins over one in a listed folder |
| `WpfStudio.App.Tests` | 1 of 1 | 1 of 1 | The shell smoke test now shows the page with one folder listed, so its row template was laid out and its bindings were checked. A passing run keeps no screenshots, so nobody has looked at it |
| The other eight suites | 1,426 of 1,427, one skipped | The same | Nothing |

Before that, in the Linux container it was written in, where WPF does not run: the solution built with `EnableWindowsTargeting` set, with 0 warnings and 0 errors; the Core cases passed, and the catalog cases passed in a scratch project that compiles `src/Shared/PreviewDependencyCatalog.cs` and its test file for Linux; the suites that run there failed only where an unchanged checkout of `main` fails, test for test; and a script matched every `StaticResource` key, converter parameter and icon name the page uses against the view and the theme.

**What review found.** Two automated reviewers read the first version and found four things, all real. The run above is of the code with them fixed. The run on the code before was cancelled by that push, so nothing here was ever run on Windows without the fixes.

- A satellite in a listed folder's culture subfolder was loaded and not watched, so rebuilding it left the preview process running with the old one. `*.resources.dll` in subfolders named like a culture are inputs to the fingerprint now, and one of the three catalog cases covers it.
- With the same file name in two searched folders, the `[XmlnsDefinition]` fallback could count a namespace as declared by one copy and stage the other. It now reads only the copy the search takes for each file name. No test stages two libraries with one name.
- On .NET Framework the Windows loader takes a native DLL from the process search path without asking the resolver, so a render that used one from a listed folder did not say so. A render now also names the modules the process has loaded from a listed folder. No test lists a folder for a .NET Framework preview, so this has compiled and not run.
- Showing the page twice in quick succession could let the earlier, slower look at the folders overwrite what the later one found. Each look is numbered and a late result is dropped. No test makes the two overlap.

Not validated: everything a person would see or do on the page; a preview on .NET Framework with a folder listed, for managed libraries, for native DLLs found on the process search path and for the report of them; a library found through `[XmlnsDefinition]` in a listed folder, and a native DLL loaded from one, on either runtime; a folder with thousands of DLLs, whose files are read on every render; and a folder on a drive that stops answering.

## Capture the running app's data as preview data (2026-12-17)

Live XAML's **Capture as preview data…** (also in the command palette) reads the selected element's DataContext in an app run with inspection and, after a review, saves it as the view's `d:DesignData` file. The inspection agent reads public properties only, to a depth of 4 and 20 items a list, cuts cycles and long text, never calls methods or commands, and leaves names that look secret empty. The IDE writes plain design data when XAML can build every object, and otherwise the same XAML marked `d:IsDesignTimeCreatable="False"`, which the preview host now reads without running constructors. No JSON format was added.

**Where this was checked.** A Linux container with .NET SDK 10.0.405, building with `EnableWindowsTargeting=true`. No WPF code ran: nothing here was seen on screen, and the agent never read a real application.

- `WpfStudio.Inspection.Agent`, `WpfStudio.Runtime`, `WpfStudio.PreviewHost` (both of its frameworks), `WpfStudio.Core` and `WpfStudio.App` built with 0 warnings and 0 errors.
- `WpfStudio.Core.Tests` built with 0 warnings and 0 errors, and its 16 new cases in `LiveDataCaptureTests` ran and passed. They compile the shared walker and the shared reader for Linux and cover: the depth and item limits with the real count, cycles, invariant text under another culture, secret names left empty without their getters running, getters that throw, commands and queries never run, long text and the time budget, plain versus constructor-free files, unticked branches, the refusals, a round trip of a captured view model without a parameterless constructor through the constructor-free reader, interface lists, the view's `d:DataContext` edit, the project item, and where the file goes. The whole suite ran with 1,591 passed and 20 failed; the failures are in `TaskFileTests`, `ScaffoldingTests` and `XamlBuildSourceLeaseTests`, which this change does not touch, and come from Windows paths, file locks and project builds in this container.
- `WpfStudio.Shell.Tests` built with 0 warnings and 0 errors. Its 3 new cases in `LiveDataCaptureViewModelTests` (unticked values and secrets kept out of what is saved, a capture with no view, a path outside the project) were compiled, not run: the suite needs the Windows desktop runtime. The file their main case saves was checked by running the same tree through the writer in a scratch program.
- Checked by reading: the review overlay's XAML (styles, brushes, converters and binding paths against the theme and the view model), the agent's dispatcher use and timeouts, and the save flow through the change review.

Not validated: capturing from a real application (the walk on its dispatcher, the 2 s limit with a slow getter, finding the element the DataContext comes from, colours and brushes written as text); the review overlay on screen; saving through the change review, the project file edit and the workspace reload; the designer drawing a captured file, plain or constructor-free, on .NET or .NET Framework; a captured file built by Visual Studio's designer; and capturing again over a file the user edited by hand.

## Go to line, replace in files, bookmarks and callers (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting` set. WPF does not run there, so no WPF code ran: nothing a person would see or click was looked at.

- `WpfStudio.App` built with 0 warnings and 0 errors. `WpfStudio.App.Tests`, `WpfStudio.Shell.Tests`, `WpfStudio.Core.Tests` and `WpfStudio.Workspace.Tests` built with 0 warnings and 0 errors.
- Only the tests this change adds were run, in the suites that run on Linux. All passed:

| Suite | Cases run | What they cover |
| --- | --- | --- |
| `WpfStudio.Core.Tests` | 100 of 100 | `LineTargetTests` (43): line, `line:column`, `+n` and `-n`, out-of-range and malformed input, file paths with a line. `WorkspaceSearchTests` (24): include and exclude patterns, every match on a line, results in path order, the line limit, binary, large and unsaved files, a cancelled search, the literal prefilter. `ReplaceInFilesTests` (25): `$1`, `${name}` and `$$`, plain text, preserving case, only the chosen lines, a file changed since the search, CRLF line ends, generated files, a UTF-16 file with a byte order mark written back intact, a buffer edited after review refusing the edit, and the review's note that files not open are saved at once and are outside Undo last workspace edit. `BookmarkAnchorTests` (8): a bookmark's line through inserts, deletes and edits above, below and on it, and through several separate edits made in one update, as a replace across a file makes |
| `WpfStudio.Workspace.Tests` | 7 of 7 | `CallHierarchyTests` (6) against an in-memory solution: callers of an implementation through its interface and base member, callers of an interface member straight to its implementations, a property's callers from its getter and setter, calls from a member including inside a lambda, a member found again by its id, and a field refused. One case in `LanguageFeatureWorkerTests` asks the real worker process over its connection and follows a caller by id |

- Compiled and not run: `CommandPaletteLineTests` (4) and `BookmarksViewModelTests` (4) in `WpfStudio.Shell.Tests`, and the updated Search pane assertions in the `WpfStudio.App.Tests` smoke test.
- Checked by reading: every binding path in the changed Search pane, Task List, editor menu, title bar menus and key bindings exists on its view model; every `StaticResource` key and converter used is defined app-wide (`IconButton`, `QuietButton`, `AccentButton`, `Presence`, `BooleanToVisibility`); the XAML files are well-formed.

**Search speed.** A scratch program outside the repository compared the old one-file-at-a-time search with the new one over 5,000 generated `.cs` files of 120 lines, with the files in the disk cache, on 4 cores that other builds kept busy (load average 25 to 33), so the ranges are wide.

| Query | Old search | New search |
| --- | --- | --- |
| A rare text, every file read | 179–319 ms | first results 4–31 ms, finished 91–132 ms |
| A common word, stopped at 2,000 lines | 33–82 ms | first results 3–40 ms, finished 58–104 ms |
| The same word, no limit (15,020 lines) | not measured | 284–438 ms |

Not validated: anything on screen, including the palette's line mode, the Replace row, the bookmark margin and marker bar colours, the Bookmarks tab and the call trail; the change review with hundreds of files; Replace in a file open in a tab with unsaved edits, outside the unit cases; bookmarks after a file is changed on disk while closed, which they do not follow; callers in XAML (event handlers and bound commands), which are not looked for; callers in a large solution, and how long they take; the search on a slow or network drive.

## Repeated XAML values (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting` set. WPF does not run there, so no WPF code ran: nothing a person would see or click was looked at.

- `WpfStudio.Workspace`, `WpfStudio.App`, `WpfStudio.Workspace.Tests` and `WpfStudio.Shell.Tests` built with 0 warnings and 0 errors.
- Only the tests this change adds, and the existing XAML cleanup and refactoring tests whose code it changed, were run, in the suite that runs on Linux. All passed:

| Suite | Cases run | What they cover |
| --- | --- | --- |
| `WpfStudio.Workspace.Tests` | 72 of 72 | `XamlRepeatedValuesTests`: colours, thicknesses, radii, sizes, font families and durations compared whatever their spelling, and invalid values left out; transparent colours and zeros not listed; suggested keys and a taken key; the minimum, and two places when a resource already holds the value; resource definitions not counted as uses; broken files skipped; a cancelled search; the project scope; a resource reached through a merged dictionary, declared in the file, or shadowed by a nearer one, and each reason a place is left out; `DynamicResource`, and `DynamicResource` forced where the resource would be declared after its use; the edit for an existing resource, for each kind of new resource in App.xaml with the `sys` namespace added once, in each file's own resources, a brush not used for a `Color`, and a file changed since the search refused; a style candidate and its edit, and elements under an implicit style left out; the **Use resource** offers at the caret and the everywhere offer's text; a new key that a dictionary searched first already holds at some places (an enclosing element's, a style's or a template's resources, the file root's, and for a merged dictionary its owner's entries and the dictionaries merged after it), left as written there and avoided by the suggested key, for values and styles, while an implicit style is no such key; and what a key means at the caret and in the search, the last merged dictionary first and a dictionary's own entries before its merged ones |
| `WpfStudio.Workspace.Tests` | 1 of 1 | `XamlRepeatedValuesIntegrationTests` asks the real worker process over its connection: search a restored project, change files on disk and unsaved ones, refuse a stale change, and the caret offers and their edit. It does not merge a dictionary into App.xaml, so where App.xaml's merged files are matched to their Source elements was checked by reading |
| `WpfStudio.Workspace.Tests` | 76 of 76 | The existing `XamlCleanup*` and `XamlRefactoringTests` cases, rerun because the cleanup's file gathering was moved into a method the search shares and refactoring offers gained the new ones |

- Compiled and not run: `XamlRepeatedValuesViewModelTests` (7) in `WpfStudio.Shell.Tests`, against a fake shell: a search listing its groups and opening a place, the chosen resource deciding which places are ticked and whether a key is needed, a key a nearer dictionary holds unticking those places and saying so, the review sending the choices and marking the list out of date, a refusal or a declined review changing nothing, **Use resource everywhere** searching again, and another workspace clearing the list.
- Checked by reading: every binding path in `XamlRepeatedValuesView.xaml` exists on its view model; every `StaticResource` key, brush and converter it uses is defined app-wide (`Badge`, `Caption`, `SectionLabel`, `QuietButton`, `AccentButton`, `CodeFont`, `BooleanToVisibility`, `Presence`); the XAML files are well-formed.

Not validated: anything on screen, including the Repeated values section and how much room it leaves the Cleanup findings below it when expanded; the change review with hundreds of places; a search over a large application, and how long it takes; a value set in code or by a binding, which is not looked at; a resource in a dictionary only a theme or a library merges.

## Application and hosts compiled ahead of time (2026-12-16)

`tools/Publish.ps1` now publishes the application, the preview host and the profiling host as ReadyToRun, as it already did the language worker: their code is compiled when the package is built, and no longer each time they start. The application asks for it through a property of its own, `AppReadyToRun`, because `PublishReadyToRun` on the command line reaches every project the application references, and the SDK then gives the .NET Framework preview hosts a runtime identifier they cannot be built for (`NETSDK1032`, `NETSDK1047`; seen in the container, and the rule in the SDK's targets does not depend on the operating system). Roslyn stays as IL in the application's folder: it runs in the language worker, which has its own compiled copy, and compiled a second time it would be 36 of the 60 MB that compiling adds to that folder. The x86 profiling host, which only reads 32-bit dumps, is unchanged.

**Where this was checked.** The packages were built and started on CI's `windows-latest` (run 49698719429 on `0b3105b`, a commit that replaced the build and test steps with the measurement and was reverted afterwards): an AMD EPYC 9V45 with 4 logical processors, .NET 10.0.16, Windows 10.0.26100. The script ran twice in one job, once with `tools/Publish.ps1` and the application's project file as they are on `main` and once as they are here, each with `-SkipTests -Zip`. Before that, both forms of the script (`-SkipTests`, and `-SkipTests -SelfContained`) ran to the end in the Linux container without a warning, with `EnableWindowsTargeting` set.

| | As on `main` | With this change |
|---|---|---|
| Whole package | 369.1 MB | 414.6 MB |
| The zip that is downloaded | 171.4 MB | 192.5 MB |
| Application (files in the top folder) | 62.5 MB, none of 68 managed files compiled | 86.6 MB, 57 of 68 compiled |
| `PreviewHost` | 5.6 MB, none of 15 | 11.6 MB, 15 of 15 |
| `ProfilingHost` without `x86` | 20.1 MB, none of 37 | 35.5 MB, 34 of 37 |
| `WorkspaceHost` | 90.0 MB, 43 of 44 | 90.0 MB, 43 of 44 |
| `ProfilingHost/x86` | 95.8 MB | 95.8 MB |

The application's files left as IL are the eight Roslyn libraries and three the compiler passes over (`Dia2Lib.dll`, `Microsoft.Bcl.Cryptography.dll`, `TraceReloggerLib.dll`).

**Start time.** Each package was started nine times, the two taking turns and swapping which went first, each start with a new data folder and no workspace. The times are the application's own `startup` lines in `Logs/performance.log`, measured from the start of the process. The first start of each is left out (3.17 s and 2.36 s): the package that went first may also have paid for reading the .NET runtime from disk, so those two cannot be compared.

| Eight starts each | As on `main` | With this change |
|---|---|---|
| Window shown, median | 2.77 s | 2.45 s |
| Window shown, least and most | 2.61 s to 2.89 s | 2.34 s to 2.54 s |
| Shell initialized, median | 2.80 s | 2.47 s |

That is 0.3 s, about a tenth, and the two ranges do not overlap. Most of the start is something else: in the compiled package's first start the UI thread was busy for 2.11 s in one stretch before the window showed, building the shell and the window, with the collector pausing for 167 ms of it. Compiling ahead does not shorten that, and nothing here looked into it.

**The hosts work compiled.** In the same run the whole preview suite passed against the published preview host (`WPFSTUDIO_PREVIEW_HOST_UNDER_TEST`, **329 of 329**), and the profiler client tests passed against the published profiling worker (`WPFSTUDIO_TEST_PROFILING_HOST`, new with this change, **4 of 4**): they record a .NET process through the worker and read the recording back.

Not validated: a start on a desktop machine, where the times and perhaps the share will differ; the first start after the machine restarts, where larger files take longer to read and compiled code could cost as well as save; how long the preview host and the profiling worker take to start, which was not timed; opening a solution; the self-contained package on Windows, which was built in the container only and never started; the release workflow itself; and an update from a package built before this change to one built after it.

## Sticky scroll (2026-12-17)

Once a C# or XAML editor of 50 lines or more is scrolled, the header lines of the scopes around the top of the view are drawn pinned over the top of the text area: at most five by default (1 to 10 in **Settings > Text editor**), the innermost kept, the last one pushed up by the end of its scope. Clicking one scrolls its header to where it was pinned and puts the caret on it. **View > Sticky scroll** and the command palette turn it on and off. The scope lists and the pinning are in `WpfStudio.Core/Text/StickyScopes` (`StickyScopeList`, `CSharpStickyScopes`, `XamlStickyScopes`, `CSharpFoldingCache`, `StickyScrollSettings`); the strip is an adorner over the text area, `Controls/Editor/StickyScrollStrip.cs`, attached by one line at the end of the `EditorSurface` constructor through `EditorSurface.StickyScroll.cs`. C# scopes are made from the brace and `#region` structure `CSharpFolding` finds, now read through a cache keyed on the text, which folding uses too (one changed line in `EditorFolding.cs`). The settings are kept in `sticky-scroll.json` in the data folder by `StickyScrollPreferences`, which the shell opens in `ShellViewModel.StickyScroll.cs`; `settings.json` is unchanged, because the shell writes it from its own list of sections. The XAML path in the navigation bar now labels elements `DataGrid#Items` or `TabItem[Header=Build]` (`XamlElementPath.cs`); that path already existed, so no second breadcrumb was added.

**Where this was checked.** Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: the strip, its colours and shadow, the click, the menu item and the settings row have not been seen.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Core`, `WpfStudio.Workspace`, `WpfStudio.Core.Tests`, `WpfStudio.Workspace.Tests`, `WpfStudio.Shell.Tests`, `WpfStudio.App.Tests` built | 0 warnings, 0 errors |
| `StickyScopeTests` (Core), natively on Linux | 26 of 26: C# scopes for nested and partial types, attributes and a `where` constraint above the header, a parameter list and a base list over several lines, `} else {`, `#region` around a member, expression-bodied and one-line members, comments, documentation and using groups left out, a file-scoped namespace taking no line; XAML scopes with a multi-line start tag, a self-closing element over two lines, comments, CDATA, a processing instruction, an unterminated quote, elements left open at the end, a stray closing tag and an unterminated comment; the pinned stack at each scroll position, the push-up boundary (0, 5 and 9.9 of a 10-unit row, then gone), two scopes ending on one line, the limit of 1, 5 and 10 lines with the innermost kept, a taller line, and the settings file's round trip and out-of-range values |
| The same, on a 20,000-line C# file and a 20,000-line XAML file | Building visits each scope at most twice (4,000 and 4,002 scopes); every scroll position, tried every seventh line, looks at no more than 100 scopes (binary search and the walk up the nesting), counted rather than timed |
| `EditorDecorationTests` (Core), natively on Linux, after folding started reading through the cache | 10 of 10 |
| `XamlElementPathTests` (Workspace), natively on Linux | 9 of 9, with the new labels and a new case for `TabItem[Header=Build] › DataGrid#Items` and a label cut short |
| `StickyScrollSettingsTests` (Shell) | Compiled only; CI is their first run. The shell, the palette and an editor's preferences share one instance; the palette entry turns it off and reads "Show sticky scroll" after; the most lines is kept between 1 and 10; the file is written and read back when the shell first asks |
| `StickyScrollStripTests` (App) | Compiled only; CI is its first run. A 250-line C# file in an off-screen window: nothing pinned at the top, the namespace, class and method pinned with line 8 at the top, four lines inside an `if` block, a click on the method's line scrolling it to its row with the caret on it, the scopes read again after an insertion, and nothing at the top again |

**Checked by reading.** `StickyScrollSettingsView.xaml` uses `{StaticResource Caption}` from `Resources/StudioTheme.xaml` (application resources) and `{DynamicResource BorderBrush}`; it repeats the two text styles of the settings page, whose own resources are not reachable when the view is built. Its bindings are `StickyScroll.IsEnabled` (two-way, settable) and `StickyScroll.MaximumLines` (two-way, settable) on the shell, and `StickyScrollPreferences.LineChoices` (`x:Static`). The View menu item binds `StickyScroll.IsEnabled`. The strip finds `EditorLineBrush` and `BorderBrush` with `TryFindResource` and falls back when they are missing; the `Pin` icon of the palette entry is in `Controls/Glyph.cs`. Editors built without a window, as in the Shell tests, never load, so the strip never attaches there.

Not validated: everything seen on screen: the strip's alignment with the text and the line numbers at every zoom and DPI, its colours in both themes, the hairline and shadow, the hover band and the hand cursor; that highlighting colours come out right for a header inside a multi-line comment or string above it; the search panel opened before the strip was attached showing under it; scrolling with the wheel over the strip; word wrap, folded regions and the CodeLens rows of another change, which the strip reads through the view's own line positions but which were not tried; the cost of drawing while a pinned line is being pushed up on a slow machine.

## Local history (2026-12-17)

WpfStudio keeps versions of the open workspace's files in its data folder (`history/<workspace key>/`: one compressed copy of each distinct text under `objects/`, and an append-only `index.jsonl`) and shows them in an overlay opened from **File > Local history…** (**Alt+Shift+H**), **File > Local history of the workspace…** and the command palette. The store, its queue and its wording are in `WpfStudio.Core/History`; capturing is `Features/History/LocalHistoryCapture.cs`, the overlay `Features/History/LocalHistoryViewModel.cs` and `LocalHistoryOverlay.xaml`, and the shell's part `ShellViewModel.History.cs`. Three events were added so text can be kept before it is replaced: `DocumentStore.Reloading`, `DocumentStore.Overwriting` (a save told to overwrite outside changes, with the disk text it read) and `WorkspaceEditTransaction.Applying`; `DocumentState.SavedText` became readable, so a save keeps the text it wrote. `DocumentSessionManager` is not changed; saves are seen through the existing `DocumentSavedMessage`, which manual and automatic saves both send.

**Where this was checked.** Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: the overlay, the menu items, the key binding and the restore in a real editor have not been seen.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Core`, `WpfStudio.Core.Tests`, `WpfStudio.Shell.Tests` built | 0 warnings, 0 errors |
| `LocalHistoryStoreTests` (Core), natively on Linux | 43 of 43: round trip and the folder it is kept in, one copy per distinct text, saves within ten seconds of the first save of their burst kept as one (and the replaced ones pruned), an hour of saves five seconds apart keeping 360 versions none more than ten seconds apart, a version kept before a restore, refactoring, discard or outside change surviving the save that follows even when it is the text just saved, what a shorter retention would remove (versions, files, deleted files) said without removing it, the encoding and byte order mark of UTF-8 with and without a mark, UTF-16 in both byte orders, UTF-32 and a code page coming back as the same bytes, the same text in another encoding kept as a new version, lines with an unknown reason, kind or property written back unchanged by a prune with the text they name, a stop giving up a prune so the edits queued behind it are written, retention, 200 per file and the workspace size limit with their texts deleted, the 11 excluded kinds of path, files over the size limit and binary text, paths outside the workspace and other spellings of one path, a last index line cut short by a crash and a damaged line in the middle, a version whose text is gone, two stores on one folder appending 40 versions at once, an index replaced by another store's prune, clearing, labels and the "changed since" filter, the wording of times and line counts, the background queue reporting a failure once, and a flush and a queued operation answered when a stop gives up on a queue held by another window's lock. Time is injected through `TimeProvider` |
| Core tests of the changed classes, natively on Linux | `WorkspaceEditUndoTests`, `WorkspaceEditGuardTests`, `DocumentTests`: 31 of 31; `DocumentTests` again after `SavedText` became readable: 20 of 20; after `Overwriting` was added: 21 of 21, the new case being a save told to overwrite outside changes showing them first, and not an ordinary save |
| `LocalHistoryShellTests` (Shell) | Compiled only; CI is their first run. Ten cases: a save keeps a version under the data folder and nothing is written next to the source; restore replaces the editor text in one change (the document's version rises by exactly one), leaves it unsaved and keeps the text it replaced; edits discarded on close are listed for a file deleted afterwards and **Restore file** writes them back; a label keeps unsaved text and filters the workspace view; edits discarded on exit are on disk before the shell has closed; a save keeps the text it wrote when the editor and the file have both changed again before it is recorded; a file never saved keeps its text when its tab is discarded, and an empty one keeps nothing; a shorter retention asks first, keeps everything when declined and prunes when accepted, and a longer one asks nothing; a deleted file saved with a byte order mark comes back with it; overwriting outside changes keeps the disk version first |

**Checked by reading.** Every `StaticResource` in `LocalHistoryOverlay.xaml` (`OverlayCard`, `IconButton`, `QuietButton`, `AccentButton`, `Caption`, `SectionLabel`, `Badge`, `ActivityBar`, `BooleanToVisibility`, `Presence`) exists in `Resources/StudioTheme.xaml`; every `DynamicResource` brush is in `Services/Palette.cs` for both themes; every icon (`Clock`, `Close`, `Layers`, `Tag`, `Copy`, `Restart`, `FolderOpen`, `Trash`) is in `Controls/Glyph.cs`; every binding names a public member of `LocalHistoryViewModel` or `LocalHistoryItem`, and the two-way ones (`SelectedItem`, `CompareIndex`, `RetentionDays`, `Since`, `Filter`, `OnlyDeleted`) have public setters. The overlay is hosted in `MainWindow.xaml` like the file group picker, with its own `DataContext`, and hides the designer's native preview while open as the other overlays do.

Not validated: everything a person would see or do in the overlay, including the question before a shorter retention, including the grouping by day, the diff and its labels, keyboard focus and Esc; **Alt+Shift+H** reaching the command from an editor; that **Ctrl+Z** in a real editor takes back a restore in one step (the code path is the one every outside change to the text takes, a single replacement of the part that differs); two WpfStudio windows on one workspace on Windows, where the lock file is a real exclusive lock rather than the advisory one tested on Linux; an antivirus scanner holding the index while it is replaced; histories with tens of thousands of versions; pruning 30 seconds after a workspace opens; and the versions kept on exit for edits the user chose not to save, which depend on the shell cancelling its lifetime after the last question, as it does today.

## SignalR hubs in the API client (2026-12-17)

A request in the API client can be a SignalR hub: the third stream kind beside WebSocket and event stream. The protocol is in `WpfStudio.Api/Streams/` (`SignalRFraming.cs`, `SignalRProtocol.cs`, `SignalRNegotiation.cs`, `SignalRSession.cs`, `SignalRRequestSettings.cs`): the JSON hub protocol over WebSockets only, with negotiation through `ApiSender` (the request's headers, sign-in, proxy and cookies), up to three negotiate redirects with their access tokens, the handshake, framing on 0x1E over bytes, all seven message types, a ping every 15 seconds and 30 seconds of silence counted as a lost connection (both settable), invoke with or without waiting, streams and their cancelling, and a `Completion` error sent back when the hub asks the client for a result. The view model is a new partial, `Features/Api/ApiStreamViewModel.SignalR.cs`; `ApiStreamView.xaml`, `ApiStreamViewModel.cs`, `ApiRequestTabViewModel.Streams.cs` and `ApiClientViewModel.Streams.cs` gained small additions. The request model is unchanged: the kind, Skip negotiation, Show pings and the methods with their last arguments are saved as one extra entry in the request's existing `messages` list, marked by a `signalR` field, which the WebSocket composer does not list.

**Where this was checked.** Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: the stream view's new rows, the kind and filter dropdowns and the offer banner have not been seen.

| Check | Result |
| --- | --- |
| `WpfStudio.Api`, `WpfStudio.Api.Tests`, `WpfStudio.App` (through `WpfStudio.Shell.Tests`) and `WpfStudio.Shell.Tests` built | 0 warnings, 0 errors |
| `SignalRProtocolTests` (Api), natively on Linux | Two messages cut at every place in two reads and every pair of places in three, several in one read, empty reads and empty messages, a 1 MB message in 64 KB pieces, a message over the limit let go with the next read, a character cut between reads, invalid JSON not losing the next message; every message type read, non-messages refused, the client's messages and handshake written byte for byte, the handshake reply and its error; arguments checked as a JSON array; negotiate responses of versions 0 and 1, redirects and errors, the negotiate and WebSocket addresses, the token left out of the log, a hub recognised by its answer; hub settings round-tripping through a saved request, remembered methods newest first and bounded |
| `SignalRHubTests` (Api), natively on Linux against an ASP.NET Core SignalR hub on Kestrel in the test process | Negotiate, connect and handshake with each step logged; Skip negotiation; a `ws://` hub address; query rows, variables and headers reaching the negotiation and the hub; a bearer token reaching the hub as `access_token` and kept out of the log; a negotiate redirect with its token and query; endless redirects stopping after three; a hub without WebSockets naming the transports it offers; a path without a hub; a plain GET recognised as a hub; a refused handshake; messages cut and joined across frames with an unreadable one between; a server-to-client invocation; invoke with a result; a `HubException` message; a wrong argument count; send without waiting; a stream's items and completion; cancelling a stream, seen by the hub; a hub asking the client for a result; client pings; hub pings keeping a connection alive; a silent hub counted as lost with a 0.3 s timeout; a hub closing with an error; closing with an invocation pending; a missing method name |
| Both classes together, with the existing `StreamTests` (Api) | 66 of 66 passed (54 new, 12 existing). With the framer made to drop a partial message at the end of each read, six of the new tests failed, the framing ones and the hub test that cuts messages across frames |
| `ApiClientSignalRTests` (Shell) | Compiled only; CI is their first run. Five cases: the kind and its methods saved and restored (and a method bringing back its arguments); a plain request saving nothing; invalid arguments disabling Invoke with the error; the filter listing the targets seen, pings hidden until Show pings, Copy; a hub-like answer offering to connect as one |

The API test project gains the `Microsoft.AspNetCore.App` framework reference for the in-process hub; nothing in `src/` references ASP.NET Core.

**Checked by reading.** Every `StaticResource` added to `ApiStreamView.xaml` (`ToolbarCombo`, `ToolbarToggle`, `ToolbarButton`, `AccentButton`, `IconButton`, `Caption`, `CodeFont`, `BooleanToVisibility`, `Presence`) exists in `Resources/StudioTheme.xaml`, as do the brushes `WarningSoftBrush`, `SurfaceBrush`, `BorderBrush` and `DangerBrush`; the icons `Plug`, `Refresh`, `Play`, `Stop` and `Copy` are in `Controls/Glyph.cs`; every binding names a public member of `ApiStreamViewModel` or `StreamEntryViewModel`, and the two-way ones (`IsHub`, `TargetFilter`, `ShowPings`, `SkipNegotiation`, `InvokeMode`, `HubMethod`, `HubArguments`) have public setters. No list, tree or editor control was added to the view, so the pane's smoke test still finds one list.

Not validated: everything a person would see or do in the stream view; a hub behind a proxy, over `wss://` with a real certificate, or Azure SignalR Service itself (its redirect was imitated by a local endpoint); a hub other than ASP.NET Core's; hub detection on a hub whose plain GET answers differently (the kind dropdown is then reached after a `ws://` connection only); a long-running connection and the log keeping up with a fast hub; and the editable method box keeping its text when a method is added to its list.

## API client history, streams and requests from code (2026-12-17)

The API client keeps each request's responses and compares them, shows `text/event-stream` responses and WebSocket connections live, and lists the HTTP calls and endpoints a solution's C# declares. What the API client had before: collections, environments, a global history of the last 100 requests sent (no responses), auth including OAuth 2.0, imports, tests and captures, the collection runner, Copy as and C# model generation. Kept responses, comparison, examples, streams, WebSockets and code scanning are new. The logic is in `WpfStudio.Api` (`History/`, `Streams/`, `Import/CodeRequests.cs`, and `ApiSender` gaining an event-stream hand-over and `ConnectWebSocketAsync`) and `WpfStudio.Workspace/HttpCallFinder.cs`, reached through a new `IWorkspaceRpc.FindHttpCallsAsync` with a default body, placed after `FindReferencesAsync`. The views are `ApiResponseHistoryView`, `ApiStreamView` and `ApiCodeRequestsView`, hosted in `ApiClientPane.xaml`. Kept responses are stored in `api/responses/<solution name>-<hash>/<request id>.json` in WpfStudio's data folder, one file per saved request, at most 200 files and 64 MB in all; `ApiRequest` gains two optional fields (`messages`, `code`) that older versions keep through their extension data.

**Where this was checked.** Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: the History and Stream sections, the In code sidebar view and the diff have not been seen.

| Check | Result |
| --- | --- |
| `WpfStudio.Api`, `WpfStudio.Contracts`, `WpfStudio.Workspace`, `WpfStudio.App`, `WpfStudio.Api.Tests`, `WpfStudio.Workspace.Tests`, `WpfStudio.Shell.Tests`, `WpfStudio.App.Tests` built | 0 warnings, 0 errors |
| `ResponseHistoryTests` and `StreamTests` (Api), natively on Linux | 21 of 21: the last 20 kept with examples never trimmed and at most ten, secrets masked in the request (secret variables, credentials) and response (`Set-Cookie` values, `Authorization`), binary bodies left out with a note, long bodies cut, two responses the same apart from `Date` and request ids, a status, header or body change named, the store's folder per solution, a damaged file set aside, a file from before these fields loading and fields it does not know kept, the folder kept within its bounds, a request id that is a path refused; server-sent events across chunk boundaries with CR, LF and CRLF, comments, `retry`, ids and a BOM, read from a local test server; the ring buffer letting the oldest go and counting them; a WebSocket echo through an in-process server with a subprotocol, a header and a variable, and a close |
| `RequestTests` and `StoreSafetyTests` (Api), after `ApiSender` and the models changed | 18 of 18 |
| `HttpCallFinderTests` (Workspace), natively on Linux | 14 of 14: `HttpClient` calls with constants, interpolation becoming `{{variables}}`, concatenation and locals; `BaseAddress` on the client, typed and named `AddHttpClient` registrations; `HttpRequestMessage`; Refit attributes; controllers with `[Route]` prefixes, inherited routes, `[controller]` and `[action]` tokens and `[NonAction]`; minimal APIs with `MapGroup` chains and locals and `MapMethods`; route constraints and defaults removed |
| `ApiClientStreamsTests` (Shell) | Compiled only; CI is their first run. Three cases: a `wss://` address makes Send read Connect; History shows before any send and says where a draft's responses are kept; finding requests in code asks for a solution when none is open |

**Checked by reading.** Every `StaticResource` in the three new views and the changed parts of `ApiClientPane.xaml` and `ApiStyles.xaml` (`AccentButton`, `ToolbarButton`, `ToolbarToggle`, `IconButton`, `QuietButton`, `Caption`, `CodeFont`, `CodeEditor`, `SelectableText`, `SectionTab`, `Segment`, `Choice`, `Hidden`, `ToneBrush`, `MethodBrush`, `BooleanToVisibility`, `EqualsVisibility`, `Presence`) exists in `Resources/StudioTheme.xaml` or `Features/Api/ApiStyles.xaml`; every `DynamicResource` brush was already used by the API client; every icon (`Clock`, `Pin`, `Diff`, `Close`, `Trash`, `Plug`, `Stop`, `Save`, `Braces`, `ArrowUp`, `ChevronRight`, `Search`, `Plus`, `Target`) is in `Controls/Glyph.cs`; every binding names a public member, and the two-way ones (`Selected`, `CompareWith`, `Filter`, `Message`, `MessageIsJson`, `SelectedSaved`, `IsExpanded`) have public setters.

Not validated: everything a person would see or do in the new views, including the diff's layout and labels, the expanding stream rows and the list keeping up with a fast stream; a real event stream from a server that keeps it open for long, and a WebSocket server other than the in-process one, through a proxy or with a client certificate; scanning a large real solution, and how long it takes; **Go to code** opening the file at its line; the clear-history menu item and its question; and the number of responses kept when two windows send the same request at once.

## Performance profiler for .NET Framework (2026-12-15)

The performance profiler now records processes on .NET Framework 4 and later. The desktop runtime has no diagnostics connection, so Windows records it: one event tracing (ETW) session takes the kernel's processor samples and context switches with their stacks, and the runtime's own events for the one process. When recording stops the runtime is asked to list its methods, and the parts are merged into one `.etl` file. The reader turns that file into the model the EventPipe recordings use, so the workbench, the findings and the agent's `trace_*` tools serve both. Recording needs WpfStudio to run as administrator, which the process list says and a refused recording explains. See [.NET Framework in the profiler's guide](docs/performance-profiler.md#net-framework).

The same change fixes the setup text Settings > Agents shows for an MCP client: with the token hidden, the `Authorization` header read `Bearer \u2022\u2022\u2022…`, because the JSON was written with an encoder that escapes everything outside ASCII. It now shows the bullets, and Cursor has an entry of its own in the form Cursor reads.

**Where this was checked.** Event tracing exists on Windows only and needs an administrator, so the recorder and the `.etl` reader ran in one place: CI's `windows-latest`, whose tests run elevated. Everything else was checked in the Linux container first, as in the entry below. The recorded program was the console fixture built for .NET Framework 4.8. Nobody has recorded a .NET Framework application through the workbench by hand, and no WPF application on .NET Framework was recorded at all.

### On Windows: CI run 39

[Run 39](https://github.com/coltonspears/WpfStudio/actions/runs/49670228146) on commit aa62175, `dotnet test WpfStudio.sln` in Release on `windows-2025` with an EPYC 7763 and 4 logical processors: **3,617 passed, 0 failed, 1 skipped** (`PinnedSdk8Tests`, gated on an SDK 8 setup). The commit that adds this entry changes documents only.

| Suite | Result on Windows |
| --- | --- |
| `WpfStudio.Profiling.Tests` | 134 of 134. Of the 92 trace cases, six are about recording .NET Framework: a running process, a program started under the profiler, a cancelled recording, a file that is not a trace, telling a .NET Framework program from a modern one, and the refusal without administrator rights (which returns at once on an elevated machine, see below). The 42 others are the memory profiler's, unchanged |
| `WpfStudio.Mcp.Tests` | 15 of 15. One records the .NET Framework fixture through the agent tools, with a real worker |
| `WpfStudio.Shell.Tests` | 1,062 of 1,062, two more than before: the workbench's view model for `.etl` files and .NET Framework programs |
| `WpfStudio.App.Tests`, the shell smoke test | Passed, unchanged: it records the modern .NET fixture through the workbench |
| The nine other suites | Core 674, Workspace 749 (1 skipped), Runtime 125, Database 52, NativeView 68, Preview 329, Inspection 224, CodeAssist 63, Api 121: all passed |

The cases that record .NET Framework fail, and do not pass quietly, when the build machine is not elevated. What they establish, on .NET Framework 4.8 (clr.dll 4.8.9363.0):

- **A running process** is found in the process list, recorded, and described: the hot method, its callers and their proportions, recursion counted once, native code as `[native code in clr.dll]`, the runtime named `.NET Framework 4.8 (4.8.9363.0)`, 25 exceptions with their message, a blocking gen 2 collection, allocation stacks, JIT time, spans with their tags and parents, the fixture's own EventSource events with their durations, the findings, the timeline, the speedscope export, and a copy of the `.etl` that opens as the same trace with nobody saying which process it is of. The process runs on afterwards.
- **Waits are measured.** Sleep, blocking on a task and lock time are within the fixture's known durations. The four lock waits (three for one lock, one on a thread with a synchronization context) are each an event with its duration and stack. The runtime reported two of them; the other two were recognized by where the thread blocked.
- **A program started under the profiler** is recorded from its first instruction (`Startup.Warm`, which runs before `Main` prints anything, is in the recording), and stopping after it ended asks it nothing.
- **Cancelling** deletes the files and ends the session; the process can be recorded again, also without processor samples.
- **An agent** records the fixture with `trace_list_processes`, `trace_start`, `trace_status`, `trace_stop` and reads it with the tools it uses for modern .NET.

These details are read from the output of runs 31 to 36, which printed each recording; run 39 ran the same cases with the ordinary output. In those runs a recording of about two seconds of the fixture was 18 to 37 MB. Stopping took about 9 seconds for a running process and 1 to 2 for a program that had ended; the second was measured before such a recording went through the merge too (the last item of the list below), so it takes longer now by a time that was not measured.

### Before CI, in the container

| Check | Result |
| --- | --- |
| Whole solution, Release, every project and target framework including net48, with `EnableWindowsTargeting` | 0 warnings, 0 errors |
| Trace cases of `WpfStudio.Profiling.Tests`, natively on Linux | 92 of 92, where main has 58. The new ones build the model by hand from what Windows logs (processor samples with weights, context switches, wakes, native frames, thread starts and ends) and check frame names as the desktop runtime writes them, the runtime's name from its file version, and span ids. The cases that record .NET Framework return at once here, so on Linux they show nothing |
| Whole Profiling suite, natively on Linux | 130 of 134. The 4 others are the `ClrHeapSnapshotTests` cases that snapshot a Windows process, as before |
| `WpfStudio.Mcp.Tests`, natively on Linux | 15 of 15; the .NET Framework case returns at once here |
| `PerformanceProfilerViewModelTests` on Wine | 19 of 19, two of them new: saving a trace offers the format it was recorded in, and a .NET Framework program of the workspace is offered under **Start a program**. The rest of the Shell suite was left to CI |

### What the build machine showed

Nothing here could be tried before CI, so the first runs were for finding out. Runs 31 to 36 ran the profiler's and the MCP server's suites only, with a listing of each recording's events in the test output; that listing and the narrowed workflow are gone again. Each run changed the code:

- **Run 31.** The recording worked at the first attempt: samples, stacks, method names, modules. The lock time was 0. It also showed threads that Windows schedules once more while they end, module names in lower case, and the runtime's own threads without names.
- **Run 32.** Still no lock time: the desktop runtime had written no contention event for the fixture's lock wait, and it enters a lock in native code the compiler calls directly, so no managed frame says "lock" either. A wait is now taken for a lock when the method that waits called straight into the runtime and the runtime itself blocked. The MCP case failed in the test helper's check for unrounded numbers, which took `4.0.30319.0` for one; the runtime is now named by its release, and the check knows a version from a number.
- **Run 33.** Lock waits were right, and showed that the runtime does report a wait for a lock that was waited for before: the second and third waits for the fixture's lock had events, the first had none. Two things were wrong. The spans had no parents: .NET Framework gives an activity a text id (`|83e4f2bf-4ab5db5501469aef.`) unless the program asks for W3C ids, and a span started under it gets W3C ids of its own and no parent span id. A span is now known by its span id when it has one and by its text id when not. And `Thread.Join` on the main thread was listed as a 126 ms lock, since it blocks inside the runtime exactly as a lock does. The recorder now asks Windows for its wake events too, to tell the two apart by who did the waking.
- **Run 34.** The spans' ids were as expected. No wake was by a thread that had ended, so the join was still a lock.
- **Run 35**, with every wake and switch around a thread's end listed. Windows logs a wake without the id of the thread that does the waking; the event is written on that thread's processor. And a thread's end has an order: it says it is ending, wakes those that wait for it some 70 microseconds later, and then loses its processor for the last time. The waking thread is now the one that last got the processor the wake was logged on, and a wait ended by a thread between the first and the last of those steps is a wait for that thread.
- **Run 36.** All of it passed: 92 trace cases and 15 MCP cases. The join was shown as waiting (127 ms of it in the whole recording), and the lock waits were the four the fixture makes.
- **Afterwards**, reading run 36's output: a program that had ended was named `.NET Framework 4` without its release, because the step that writes the images' versions into the file was skipped when there was nothing to merge. It is no longer skipped, and both recordings are checked for the release; run 39 is the run that checked it.

### Not validated

- **A WPF application on .NET Framework.** The fixture is a console program. One of its threads has a synchronization context that is told of waits, as a WPF dispatcher's is, and its waits are read correctly; a real message loop, the UI thread being recognized, and UI-freeze findings were not recorded on .NET Framework.
- **The workbench by hand**: starting WpfStudio as administrator, the marked process list, **Start a program** with a .NET Framework project, the strip while recording.
- **Without administrator rights on Windows.** The case that checks the refusal and the hint in the process list runs only where the tests are not elevated. CI's are, so that case has run nowhere.
- **32-bit processes, .NET Framework 4.0 to 4.7.2, and other Windows versions** than the build machine's.
- **Recordings of real size.** The longest was three seconds. Every process on the machine is sampled while one is recorded, so files grow with the machine's load, not only with the program's.
- **A lock recognized by where the thread blocks** is a deduction. Waiting for one of the runtime's own locks looks the same, and so may a wait method the compiler folded into its caller; the event says how it was recognized.
- **A recording another tool made.** A whole-machine `.etl` from PerfView or `xperf` is read with the busiest .NET process chosen; none was opened.

## Pickers and checks in more forms (2026-12-17)

A further pass after *Dropdowns and checks wherever the valid values are known*. Every `TextBox`, editable `ComboBox` and text prompt under `src/` was listed again; files other open changes were editing were left alone, and so were search boxes, filters, messages and other free text. Eleven inputs changed. In each, the reason a value would be refused is said under the box while it is typed, the command that would use it is off until it is fixed, and values that were accepted before still are:

| Input | Before | Now |
| --- | --- | --- |
| Project properties, launch profile: environment variable name | Text; a row with no name was dropped on save without a word | Editable dropdown of twelve well-known .NET and ASP.NET Core variables with what each does; a value with no name, a name with `=` or a control character holds **Apply** and says why |
| Launch profile: program and working folder | Text | A path that is not there, or is a folder where a file is wanted (or the reverse), is a warning under the box, checked off the UI thread after a pause; it does not hold **Apply**, since the program may not be built yet. `$(…)` and `%NAME%` are not checked |
| Packages: package ID | Checked when **Install** ran | The command's own rule under the box while typed; **Install** off until it passes |
| Packages: version | Checked when **Install** ran | Floating versions, ranges, MSBuild properties and one-number versions named under the box with **Install** off; a version the feed does not list is a warning only |
| DevOps, new pull request: target branch | Editable dropdown of the remote's branches; a wrong name was refused by the server | The same list, filled with the repository's default branch if missing; a branch the remote does not have, the source branch itself, or a name that differs only in case is named under the box, with **Create** off. A list of 1,000 or more branches is treated as unknown, and so is a list that has not loaded |
| New pull request: linked work items | Text; anything that was not a number was skipped | A token that is not a number is named under the box, with **Create** off |
| DevOps pipelines: **Run** | A text prompt for the branch | A form in the pane: an editable dropdown of the remote's branches, read when the form opens and cancelled when it closes; a name Git would refuse holds **Run**, a name the list lacks (a tag, say) is a warning. Enter runs and Esc closes |
| DevOps access: branch name template | Text; a template without `{id}` was refused on **Save** | Editable dropdown of three templates; a template without `{id}` holds **Save**, and an unknown placeholder or a lone brace is a warning, since such templates were saved before |
| XAML refactoring, Wrap in: container | Text; a bad name failed when applied | Angle brackets, spaces, a property element, two prefixes or an invalid name are named under the box, with **Apply** off |
| Memory profiler: DAC path from the options | Failed when a dump was opened | Checked off the UI thread when it changes; a missing file, a folder or a relative path holds **Open dump** and **Capture** and says why; a file not named like a DAC is a warning |
| Performance profiler: more providers | Refused when recording started | Each entry checked by the recorder's rules (name, hexadecimal keywords, level 0 to 5 or its name, key=value) under the box; **Start** and **Launch** off until it reads; **Open trace** is not held |

Left as they were, with the reason: files that other open changes edit (the API client, the designer, the Git, Settings, Tests, Tasks, Problems and Search panes, New item, the run toolbar, status and title bars, the debugger pane, breakpoint conditions, the inspection pane, XAML cleanup, and the shell's rename and generate prompts); Solution Explorer forms; DevOps hidden states (the workbench holds no list of the project's states); the work item **Create branch** prompt (Git checks the name); the local history label and file group names, the profile name and arguments, and every search box and filter, which are free text.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. It was compiled there with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not a changed view, and not the Shell suite.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, through the Shell test project | 0 warnings, 0 errors |
| `WpfStudio.Core.Tests` and `WpfStudio.Shell.Tests` | Compile with 0 warnings, 0 errors |
| `ChoiceInputTests` in the Core suite, natively on Linux | 104 of 104 passed: environment variable names, Windows paths and their notes, the package ID and version rules, branch targets, work item numbers, run branches and branch templates, Wrap in containers, DAC paths and names, the provider entries, and the pause that drops a superseded check |
| The same suite with two rules broken on purpose (the `=` in a variable name, and level 6 for a provider) | 2 failed, naming those cases; the rules were then put back |
| New Shell cases (14) and the changed pipeline run case | Compiled, not run: each conversion's message and held command through its view model, Install getting the ID and version as typed, the box's rules matching what the package command is given, the pull request target and work items, the run form with its branch list, the branch template, launch profile variables and path warnings that do not hold **Apply**, the DAC path, Wrap in, and the provider entries. They wait for a condition with a two-minute limit and never sleep a fixed time |

Checked by reading: each new binding names a public member of its DataContext; `Presence`, `BooleanToVisibility`, `DangerBrush`, `WarningBrush`, `CodeFont`, `Caption`, `Card`, `IconButton`, `AccentButton` and `FocusWhenTrue` exist where they are used; no new `MessageBox`, `Dispatcher.Invoke`, `.Result` or `.Wait()` in `src/`.

Not validated, and to be checked on Windows: every changed control as drawn and with the keyboard (arrows, type-ahead, Enter, Esc, typing past the list); the run form's focus when it opens; the environment variable dropdown inside the profile grid; the path warnings on a real project; the branch lists against Azure DevOps and GitHub; both themes; and the Shell suite.

## Inline values while debugging (2026-12-17)

While the debugger is stopped in an open C# file, each line of the stopped method from its signature down to the stopped line ends with the values of the variables it uses (`name = value`), members of `this` included; values that changed since the previous stop in the same frame are drawn in the warning colour. **View > Inline values while debugging** and a palette entry turn it off and on, and the choice is saved in `debug-inline-values.json`.

**Where this was checked.** The change was written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`, with no Windows machine and no Wine. No WPF code ran: no editor drew a note, no menu opened, and no program was debugged with netcoredbg.

| Check | Result |
| --- | --- |
| `src/WpfStudio.App`, Debug | 0 warnings, 0 errors |
| `tests/WpfStudio.Core.Tests` and `tests/WpfStudio.Shell.Tests`, compiled | 0 warnings, 0 errors |
| `DebugInlineValuesTests` in the Core suite, run on Linux | 69 of 69 passed: names found and skipped in regular, verbatim, raw, UTF-8 and every form of interpolated string (holes read, doubled braces and format clauses skipped, strings nested in holes), character literals, line and block comments and preprocessor lines; member access, conditional access, aliases, named arguments, property patterns, object initializers and with expressions ignored; members of `this`, a local hiding a member; order and one value per name; shortening, the four-value limit; changed marks across two stops and the same stop read twice; the range walk (signature over several lines, lambdas, regions, a `where T : class` method in a record, expression-bodied members, top-level statements, the 400-line cap); an empty variable list; the saved toggle; a 5,000-line file whose work, counted in characters the scanner looked at, stays within twice the stopped member's length |
| The same suite with interpolation holes skipped and object initializers not recognized, on purpose | 10 failed, naming those cases; the code was then put back |
| New Shell cases in `DebugInlineShellTests` (6) | Compiled, not run: values appear on a stop and clear on continue, the last stop's frame is not read again at the next stop, values follow the frame chosen in the call stack to another file, nothing is read or shown when turned off (and the saved choice is read), a changed value is marked at the next stop, editing the stopped file works the notes out again without reading the debugger, closing the file clears them, and the editor reports the width of a line's values for the blame note. They drive the shell's `DebuggerViewModel` with a stand-in for the program's values and wait for a condition with a deadline |

**Checked by reading.** The View menu item binds `InlineDebugValues.ShowValues`, a public settable property of the shell; the notes use `InlayHintBrush` and `WarningBrush`, which both themes define; the editor adds one line to the `EditorSurface` constructor and the blame note's position adds the width of the line's values (`GitBlameLineNote.cs`, one changed line); nothing is computed while the debugger is not stopped, and drawing only looks up the visible lines in the map computed at the stop.

### Not validated

- **Real debugging with netcoredbg**: the scopes and the members of `this` as it reports them (its `Static members` and `Non-Public members` groups are not names, so they never match), values of a real program, a step without a `continued` event, and the values clearing while the program runs.
- **The editor as drawn**: the notes' placement after the text, word wrap, folded lines, zoom, both themes, and the blame note starting after the values on the caret's line.
- **The Shell cases** above, which run first on Windows CI.
- **The range is lexical**: it comes from brace blocks, not from the language service, so a member whose braces are unbalanced by broken text, or a stop inside a property or an expression-bodied member, annotates fewer lines than it could.

## Debugger parity with Visual Studio (2026-12-17)

Run to cursor (Ctrl+F10), Restart debugging (Ctrl+Shift+F5), changing a local's or a watch's value while paused, an Immediate tab, exception settings by type with a fuller exception report, breakpoints on a function by name, Delete all breakpoints (Ctrl+Shift+F9), frame locations and thread ids in the call stack, DataTips that expand with Add to watch and Copy value, and Just My Code and step filtering in the Debug menu.

**Where this was checked.** The change was written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`, with no Windows machine and no Wine. No WPF code ran: no window, pane, menu or DataTip was drawn, and no program was debugged with netcoredbg.

| Check | Result |
| --- | --- |
| `src/WpfStudio.App`, Debug, after each commit | 0 warnings, 0 errors |
| `tests/WpfStudio.Core.Tests` and `tests/WpfStudio.Runtime.Tests`, compiled | 0 warnings, 0 errors |
| New Core cases, run on Linux | 73 of 73: `RunToCursorTests` 4, `DebugRequestsTests` 10 (each request is refused without its capability and sent with it, against a scripted adapter answering with netcoredbg's capabilities), `ImmediateWindowTests` 39 (parsing of expressions, assignments and compound assignments, a compound assignment whose target has a call or an index left to the adapter as typed, history), `ExceptionBreakSettingsTests` 20 (the `setExceptionBreakpoints` arguments for each choice, with and without filter options, and type names) |
| New Runtime cases | Compiled only, not run: Runtime tests need Windows. 6 in `DebuggerFlowTests` against the fake adapter's new `debug-parity` scenario (setVariable, the Immediate tab, an Immediate result from an earlier stop that does not open, Run to cursor's own breakpoint and its removal, function breakpoints and exception types sent before `configurationDone`, and an adapter without `supportsSetVariable` never asked to change a value) and 2 in `BreakpointStoreTests` (exception settings and function breakpoints saved and loaded) |

No other suite was run. `WpfStudio.Shell.Tests` and `WpfStudio.App.Tests` were not changed; both compiled against the change with 0 warnings and 0 errors.

**Checked by reading.** Every XAML binding and resource key the change adds (`DebuggerPane.xaml`, `ShellTitleBar.xaml`, `RunToolbar.xaml`, `MainWindow.xaml`, `EditorMenus.xaml`) against the view model members and the theme's brushes, styles and icons; the Debug menu's new items against the shell's commands; and that a capability absent from `initialize` leaves the earlier behaviour: values read-only with a tooltip, function breakpoints marked unsupported, exception settings reduced to the two filters.

**What netcoredbg supports.** Read from `src/protocols/vscodeprotocol.cpp` and `src/debugger/evaluator.cpp` at tag 3.2.0-1092, the pinned version, which match `master`. It advertises `supportsSetVariable`, `supportsSetExpression`, `supportsFunctionBreakpoints`, `supportsConditionalBreakpoints`, `supportsExceptionInfoRequest`, `supportsExceptionFilterOptions` and the filters `all` and `user-unhandled`, but not `supportsExceptionOptions`. Filter options take a condition of type names separated by spaces or commas, and a leading `!` excludes them. `setVariable` and `setExpression` evaluate the new value as an expression. `evaluate` ignores its context. `exceptionInfo` details carry the full type name, message, stack and one inner exception at each level. It sends a `capabilities` event before answering `initialize`. It does not implement `gotoTargets`/`goto`, `restart`, `stepInTargets` or `dataBreakpoints`, so Set next statement and data breakpoints are not offered, and Restart stops and launches again. `attach` reads neither `justMyCode` nor `enableStepFiltering`.

**Not validated**, and to be checked by hand on Windows with netcoredbg:

- Any of these features in the running application: the pane, the menus, the toolbar button, the shortcuts and the editor's context menu.
- Run to cursor against a real program, above all into a line in a file with no breakpoints yet, a line with no code, and a stop elsewhere first.
- Restart's save, build and launch, and its refusal for an attached process.
- Editing a value in the tree: focus, Enter, Escape, F2, losing focus, and a refused value.
- Exception filter options with real type names, inner exceptions in the report, and an exception thrown before `configurationDone`.
- Function breakpoints with a module prefix, with parameter types, and with a condition.
- The DataTip tree in the hover card, its buttons, and Copy value through the clipboard service.
- Keyboard and screen-reader access to the new controls, and both themes.

## More MCP tools for coding agents (2026-12-17)

Fourteen tools were added to the MCP server: `code_actions` and `code_apply_action`, `coverage_run`, `coverage_summary` and `coverage_file`, `search_text`, `tasks_list`, `tasks_run`, `tasks_status` and `tasks_cancel`, `packages_list`, `git_status`, `git_diff` and `git_log`, and `api_requests_list` and `api_send`. Each answers from the pane that already does the work. See [MCP server](docs/mcp.md).

**Where this was checked.** In a Linux container with the .NET SDK 10.0.405, building with `EnableWindowsTargeting`. No WPF code ran: nothing here was run on Windows, under Wine or by hand, and no MCP client other than the tests' own was connected.

**Ran natively on Linux.**

| Suite | Filter | Result |
| --- | --- | --- |
| `WpfStudio.Mcp.Tests` | `McpWorkspaceToolsTests` | 27 of 27. A real server over HTTP with fake hosts: each tool's access level, input and output schema, paging and cuts, the errors a model reads, action ids carrying the document version, coverage ranges, the Git diff budget, that credential headers never come back from `api_send`, and that `api_send` sends a GET, HEAD or OPTIONS request at Control but refuses a POST, PUT, PATCH or DELETE, whatever its case, before anything is sent unless Start programs is on |
| `WpfStudio.Api.Tests` | `AgentRedactorTests` | 6 of 6. What `api_send` returns has taken out a value captured into a secret variable, a renewed token and its new refresh token echoed by the server, a cookie the server set, and every credential of the request, with a longer secret never cut by a shorter one |
| `WpfStudio.Core.Tests` | `TaskOutputTailTests` | 3 of 3. The task output tail drops escape sequences, keeps only the newest lines, keeps a last line without a line break once the output ends, and is read while it is written |

**Compiled only.** `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors. `ApiClientAgentSendTests` (an agent's send through the API client, whose capture into a secret variable does not come back) runs only on Windows CI. The new `AgentWorkspaceShellTests` (the host before the shell exists, each tool without a workspace, the API client's empty catalog, personal tasks) and the two new cases in `TasksViewModelTests` (an agent's run of a cmd.exe task, its output tail, and its refusals; a run whose last line has no line break) run only on Windows CI.

**Checked by reading.** That an agent's search builds the same file list as the Search pane and leaves the pane alone; that `code_apply_action` goes through the same unloaded-project question and change review as Ctrl+., and lists the action again at the same place when the editor's own Ctrl+. replaced the language service's list; that the API client judges the method of the saved request it found, before it resolves the environment or sends anything; that the one-line change to `TasksViewModel` only adds the tail beside the problem matcher; that `packages_list` runs only the local `dotnet list package` the consolidation check runs, never `--outdated` or `--vulnerable`.

**Not validated.**

- Any of it on Windows: the change review opening for an agent's quick action, a coverage run with coverlet and the Microsoft collector, a task's output reaching its tail through ConPTY, `dotnet list package` on a real solution, Git on a real repository, a request sent through the API client's proxy settings.
- A quick action on a closed file, whose version the language service counts as 0.
- `api_send` with OAuth 2.0 renewal, and with a server that echoes credentials in a form other than the one sent (such as URL-encoded).
- A task's last line without a line break is kept once its program has exited; if the terminal delivers more of that line after the exit, the rest shows as a line of its own.

## Performance profiler and MCP server (2026-12-15)

Two features were added together. The **performance profiler** records a modern .NET process over EventPipe, or starts one so that its startup is recorded, and shows a thread timeline, a flame graph, a call tree, hot spots, events with their stacks, automatic findings and a comparison of two recordings. The **MCP server** offers the IDE's own tools to coding agents over Streamable HTTP on the loopback interface: the trace tools, the memory profiler's, and the workspace's. It is off by default. See [performance profiler](docs/performance-profiler.md) and [MCP server](docs/mcp.md).

**Where this was checked.** The change was written in a Linux container with no Windows machine, and checked there first: natively where the code is portable, and on the .NET 10.0.16 Windows desktop runtime under Wine 9.0 where it is WPF. The pull request's CI then ran the whole solution on `windows-latest`, and that is the only run on Windows. Nothing here ran on the Windows workstation the rest of this record describes, nobody has used the application with these features by hand, and no third-party MCP client was connected.

### On Windows: CI run 28

[Run 28](https://github.com/coltonspears/WpfStudio/actions/runs/49571351131) on commit 2216252, `dotnet test WpfStudio.sln` in Release on a Xeon 6973P-C with 4 logical processors: **3,579 passed, 0 failed, 1 skipped** (`PinnedSdk8Tests`, gated on an SDK 8 setup).

| Suite | Result on Windows |
| --- | --- |
| `WpfStudio.Profiling.Tests` | 100 of 100. The 58 trace cases start the workload fixture and record it through EventPipe on Windows, attached and launched, and run the worker and its client over the worker's named pipe. The 42 others are the memory profiler's, unchanged |
| `WpfStudio.Mcp.Tests` | 13 of 13, with real Kestrel, real HTTP and a real worker |
| `WpfStudio.Shell.Tests` | 1,060 of 1,060 (main has 1,004). Among them the server controller with real Kestrel and DPAPI in the application's composition, and the workspace tools against the real shell |
| `WpfStudio.App.Tests`, the shell smoke test | Passed. In the real `MainWindow` with the worker this configuration built, a new step shows the Performance workbench, finds the workload fixture in its process list, records a round of its work, stops, and opens the overview with the timeline, hot spots with the inspector (`Orders.Hash(int)` and its caller `PriceOrder`), the flame graph, the call tree and the events. The pane then goes through the same tab switches, close and reopen, and layout save, restore and reset as the other retained panes, and Settings > Agents is shown. WPF reported no binding error in the whole run |
| The nine other suites | Core 674, Workspace 749 (1 skipped), Runtime 125, Database 52, NativeView 68, Preview 329, Inspection 224, CodeAssist 63, Api 121: all passed |

Runs 25 and 27 came first and failed; what they found is in the list below. Run 26 was replaced by a newer push before it finished.

### Before CI, in the container

The solution was compiled with .NET SDK 10.0.405 and `EnableWindowsTargeting`. Recording and analysis, the worker and the MCP server ran natively on Linux against a real .NET 10 process. WPF code ran under Wine with a virtual display, the Shell test assembly through xunit's runner API in place of `dotnet test`, each test class in a process of its own.

| Check | Result |
| --- | --- |
| Whole solution, Debug and Release, every project and target framework including net48 | 0 warnings, 0 errors |
| Trace engine, natively on Linux (`WpfStudio.Profiling.Tests`, the `Tracing` cases) | 58 of 58. `WpfStudio.TraceWorkload`, a fixture with a known shape, is started as a real process and recorded through EventPipe, attached and launched; the analysis is compared with that shape: the hot method and its callers, recursion counted once, the main thread's states (running, lock, sleep, blocked on a task), exact contention and span durations, allocation stacks, the findings, a comparison of two runs, the speedscope export, a cancelled recording, a file that is not a trace, four requests at once to record one process, a recording stopped with eight traces open. The model is also checked on hand-built samples, and the worker and its client through a real worker process over its pipe |
| Whole Profiling suite, natively on Linux | 96 of 100. The 4 others are `ClrHeapSnapshotTests` cases that snapshot a Windows process; they pass on Windows |
| MCP server (`WpfStudio.Mcp.Tests`), natively on Linux | 13 of 13, through real Kestrel and real HTTP requests: 401 without or with a wrong token, 403 for a foreign `Host` or `Origin`, no listener on any non-loopback address, a weak token, a privileged port and a taken port refused at start, the instructions and tool annotations a client receives, a client of an earlier protocol revision served without a session, tools the user did not allow missing from the list, the setup text for each client; an investigation end to end with a real worker and a recorded process (list, start, status, stop, summary, hot spots, call tree, method, timeline, events, groups, compare, export, close); results that are bounded and say so; errors that name the fix; the memory tools against a scripted profiler, captures taken at the same time included |
| New Shell cases on Wine | 54 of 54: the workbench's view model against a scripted profiler (17), name and number formatting (26), the server controller with real Kestrel and DPAPI in the application's composition (7), and the workspace tools against the real shell (4) |
| Whole Shell suite on Wine | 88 classes. 957 cases passed and 82 failed; the other 21 of the 1,060 are in `WorkspaceOperationTests`, which waited on a build that could not start and was stopped after its first case. Each failure's message names a cause that Wine or the container supplies: 43 could not start `git` and 25 could not start `dotnet`; 5 `ShellAssetTests` cases read no target framework from a project that could not be evaluated; 2 changed an access control list; 4 look for the repository above the test output, where the runner's folder is not (`WorkbenchIdTests`, `ThemeTests` and two `MemoryProfilerClientTests` cases); 1 expects Windows' `whoami`; 1 runs a shell task; 1 is a cancelled build. None is in a new case or reaches the new code. This run was not compared with a run of the unchanged code, so that reading rests on the messages and not on a difference. The new classes and the three this change touches (`CompositionTests`, `WorkbenchTests`, `WorkbenchIdTests`) were run again on the committed build: 108 of 109, the one being `WorkbenchIdTests`' search for `MainWindow.xaml`, whose check was repeated by hand against the repository and holds. After the review fixes below, the six classes they touch ran again: 80 of 80. On Windows all 1,060 pass, which settles the reading of the 82 |
| The workbench drawn by WPF on Wine, from two recordings of the fixture, in the Dark and the Light theme | 21 pictures each of the real `PerformanceProfilerPane` and `SettingsView` over a real `TraceProfilerEngine`: the empty state, overview, timeline with a range and a followed thread, zoom, flame graph, call tree, hot spots with the inspector, events with details and grouped, comparison, options, and Settings > Agents off and on with the server running. WPF reported no binding error from the new views. The pictures in `docs/images/performance` and `docs/images/mcp` are from this run |
| `tools/Check-Prerequisites.ps1` and `tools/Publish.ps1` | The first ran under PowerShell 7 on Linux and reports the ASP.NET Core runtime; the second was only parsed |

Still not validated, and to be checked by hand on Windows before this is relied on: attaching to a WPF application, and with it the UI thread being recognized and UI-freeze findings on a real message loop (the fixture CI records is a console program); the workbench with a mouse and keyboard (dragging a range, the wheel, keyboard movement in the flame graph); **Go to source** against a loaded solution; the worker published by `tools/Publish.ps1` and the self-contained package with the ASP.NET Core runtime in it; any real client (Claude Code, Cursor, VS Code) connecting to the server in the running application; recording overhead on the profiled application; and traces of long sessions (the largest read here was a 4-second recording of 8,000 samples).

Two things about Wine, so that nobody chases them on Windows. Wine's `tdh.dll` lacks functions TraceEvent calls when it reads a trace on Windows, so the runs used a stand-in that answers "not found"; Windows has the real one. And while the X pointer rested over the window, the UI thread blocked inside Wine with no CPU use; the runs used a display wider than the window so that it did not. Neither has shown itself on Windows: the trace cases read their traces there in CI, with the real `tdh.dll`, and the smoke test ran the workbench there. CI does not rest a pointer over the window, so the second has not been tried on Windows as such.

Checking, CI and a review found these, all fixed in this change:

- **The server could listen where it was not told to.** ASP.NET Core reads listen addresses from the environment and from an `appsettings.json` in the current directory, and WpfStudio's current directory is wherever it was started, which can be a web project. A case that sets both failed (the server answered on the extra port) until the host stopped reading outside configuration. The other checks, the caller's address and the token, stood behind it throughout.
- An unreadable `.nettrace` surfaced as an unexpected failure, in the workbench and in `trace_open`. Both now say that the file is not a readable recording.
- The setup text on the settings page showed the token in the clear while the token field above it was masked. It is masked until **Reveal**; **Copy** copies the real text.
- The client list named clients that do not read the offered `mcpServers` entry. It now names Claude Code, Cursor and VS Code only. No client was connected, so the three setup texts follow each client's documented format and are not confirmed against the client itself.
- In the first pictures the flame graph was one hue, a method's caption repeated its namespace as its module, event groups measured in bytes dwarfed those measured in time, and the overview and Events did not show the selected range. Each was changed and drawn again.
- **CI run 25** failed one case: the shell smoke test lists the retained panes by name and did not expect the new one. The list has it now, and the smoke test got the step described above.
- Writing that step showed that the process list of the workbench's first refresh could arrive after the reader had picked a process, and drop the choice. The selection is now read when the list arrives.
- **A review of the pull request** (Cursor Bugbot) made four findings, each confirmed against the code. "My code" started off in the workbench while the guide and the agent's tools have it on; it starts on. Two requests at once could record the same process twice; the engine takes the process before it connects. A recording stopped with eight traces open was reported as unreadable although its file was whole; the failure now names the file. Memory captures started together could each find room under the limit of three; a capture takes its place before it reads the heap. The three races each have a case that fails against the code as it was.
- **CI run 27** failed two cases, both races in test code. The smoke test's Live XAML step, which this change does not touch, asserted a picked element's layout before the inspected application had answered whenever the view model's own 250 ms refresh was the one that saw the pick; it now waits for the read. And the MCP test helper cached a client's tool schemas with a check, an await and an add, which the new concurrent case tripped; with the helper as it was that case fails ten runs of ten here.

One decision to know about: hosting the server in the IDE makes WpfStudio itself depend on the ASP.NET Core 10 runtime. The .NET 10 SDK, which WpfStudio already requires, installs it, and the self-contained package carries it. The alternative, a separate server process that talks to the IDE over a pipe, was not built.

## A local mock server for the API client (2026-12-17)

**Mock server** on the API client's toolbar serves routes made from a collection, from the OpenAPI description kept with it, or by hand, on 127.0.0.1, with a log of the requests it received. Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`; no WPF code ran.

- **Ran here, natively:** the 16 cases of the new `MockServerTests` in `WpfStudio.Api.Tests`, all passing in each of six runs. Each starts the server on a port the system chose and talks to it with a real `HttpClient` or a raw socket: route precedence (literal over parameter over a trailing `*`, more conditions first, exact method over `ANY`, then order), query and header conditions, path parameters and `{{variable}}` substitution (secret variables are not filled in, and a parameter whose value is itself `{{name}}` is not read again), sequence and `x-mock-response` responses, a delay held by a gate the test opens while another request is answered (no clock, no sleep), a chunked request body, bodies over the limit refused with 413 with and without chunking, the start of a long body in the log, the 404 that lists the routes, CORS preflight off and on, eight requests held in the server at once, malformed request lines, bad chunk sizes, two Content-Lengths, oversized headers, a foreign `Host` refused with 403, half a request, `HEAD`, a stop with an idle connection open that frees the port for the server and for another listener, route edits applied while running, and routes from a collection and from an OpenAPI 3 fixture.
- **Only compiled:** the App (`Features/Api/Mocking/`: the view model, the route and response editors and `MockServerView.xaml`) and `WpfStudio.Shell.Tests` with the new `MockServerViewModelTests` (four cases: mock a collection, serve it and read the saved routes back in a new client; Use in environment; mock the kept OpenAPI description and ask before replacing; stop when the solution closes and when the client is disposed). CI is their first run. Both built with 0 warnings and 0 errors.
- **Checked by reading:** every `StaticResource` and `DynamicResource` in `MockServerView.xaml` (`RouteRow` is the view's own; the rest are in `ApiStyles.xaml`, merged by its absolute pack URI, or in `StudioTheme.xaml`), every binding path against `MockServerViewModel`, `MockRouteViewModel`, `MockResponseViewModel` and `MockLogEntryViewModel`, that read-only sources are bound one way, and the glyph names (`Plug`, `Play`, `Stop`, `Copy`, `Close`, `Plus`, `Trash`, `Layers`, `Braces`, `Globe`).
- Three lines were added to existing API client files, away from the response area and from `ApiRequestSections.xaml`: the toolbar button and the view's host in `ApiClientPane.xaml`, and the call that tells the mock about the solution in `ApiClientViewModel.SetWorkspace`. Nothing is added to start: the view model is made when the API client's pane binds to it, and the routes are read when the mock server is first opened.

Not validated, for a Windows machine:

- The view itself in both themes: the routes grid with its editors in cells, row selection when a cell's control takes focus, the splitters, and the log as requests arrive.
- A WPF application, a browser page with CORS, and `curl` against the mock on Windows; `ExclusiveAddressUse` on the listener, a port Windows reserves (refused with a message), and the server stopping as WpfStudio exits.
- Mocking a large OpenAPI description (hundreds of operations) for the time it takes and how the grid scrolls.

## Code coverage (2026-12-17)

The Tests pane runs tests with code coverage, shows a summary by assembly, namespace, type and method, and the editor gets a margin of covered, partly covered and uncovered lines. Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`; no WPF code ran.

- **Ran here, natively:** the 48 new cases of `CoverageTests` in `WpfStudio.Workspace.Tests` (reader, names, generic types of one name, overloads whose bodies are in classes of their own, path mapping, exclusions, merging, the next uncovered stretch, staleness, changed lines, export, HTML, keeping a result per workspace, collector choice and the run's arguments), all passing, and the 28 existing cases of `TestRunReadingTests`, whose argument building this change extends, all passing.
- **Real reports:** coverlet.collector 6.0.4 and Microsoft.CodeCoverage 17.14.1 (the Microsoft collector, `--collect "Code Coverage;Format=cobertura"`) both ran here, on Linux, against a small library with a partial class in two files, a nested class, a generic class, an async method, an iterator, a lambda and a local function. Both reports are pinned in the tests with the folder renamed to `C:\src\Shop`, so Windows paths are read on Linux. They differ as expected: coverlet writes paths relative to a source and nests with a slash, the Microsoft collector writes absolute paths, nests with a dot, includes the test assembly, and counts a line twice when a lambda on it has a class of its own (its header says 30 of 32 lines where there are 30 lines; the merge counts each once).
- **Only compiled:** the App (view models, the coverage margin, `CoveragePane.xaml`, the Tests pane, menu and key bindings) and `WpfStudio.Shell.Tests` with the new `CoverageViewModelTests`, which runs a real xUnit project with coverage through the shell, checks the line states, the editor's coverage and **Next uncovered code**, the kept result and **Clear**. CI is its first run.
- **Checked by reading:** every `StaticResource` and `DynamicResource` key in `CoveragePane.xaml` and the two lines added to `TestsPane.xaml` (`CoverageBar` and `RowGlyph` are the view's own), every binding path against `CoverageViewModel` and `CoverageNode`, the glyph names (`Gauge`, `Eye`, `Export`, `Trash`, `Diff`, `Filter`, `Close`, `Package`, `Symbol*`), and that read-only sources are bound one way. Alt+Shift+PageDown and Alt+Shift+PageUp were not bound before.
- A plain run is unchanged: without coverage the request carries none and `CreateTestArguments` yields the same arguments as before (a test compares them). The margin is zero wide and has no handlers on the text until a file has coverage.

Not validated, for a Windows machine:

- A coverage run in the real application, the coverage view and the margin as they look in both themes, the badge over the test details, tooltips, and the margin's position beside the Git change bars.
- The Microsoft collector on .NET Framework test projects; SDK-style ones get the same `--collect` argument, non-SDK-style ones run without coverage and say so. Microsoft.Testing.Platform projects were not tried.
- Changed-lines coverage against a real repository: it uses the Git pane's own status and committed text, which were not run here.
- A report of tens of megabytes in the application; the reader streams, and 200,000 lines were read in a test.

## Build insights (2026-12-17)

**Build > Build with timing report** and **Rebuild with timing report** (and the command palette) run the same build as **Build** and **Rebuild** with one MSBuild file logger added, `-flp9:PerformanceSummary;Verbosity=normal;Encoding=UTF-8;LogFile=<temp file>`, and with `DOTNET_CLI_UI_LANGUAGE=en` and `VSLANG=1033` set for that one process, so the log is in English whatever the machine's language. The log is read into a report of projects, targets and tasks, a short "What stands out" list, and a comparison with the last timed run of the same scope (the same loaded projects, by a hash of their paths relative to the solution), configuration and kind; the last 20 runs of a workspace are kept in `build-insights/` under the data folder. The reader and the rules are in `WpfStudio.Core/Build/Insights`, the capture in `WpfStudio.Workspace/BuildService.Insights.cs` (with one added line at the start of `BuildService.RunProcessAsync`), the overlay in `Features/BuildInsights`, and the shell's part in `ShellViewModel.BuildInsights.cs`. The build coordinator is not changed.

**Where this was checked.** Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: the overlay, the menu items and the palette entries have not been seen.

| Check | Result |
| --- | --- |
| `WpfStudio.Core`, `WpfStudio.Core.Tests`, `WpfStudio.App`, `WpfStudio.Shell.Tests` built | 0 warnings, 0 errors |
| `WpfStudio.Core.Tests.Build.Insights`, natively on Linux | 51 of 51: the ten captured logs read into projects, states, restore, targets, tasks, warnings and errors; the reader with de-DE, fr-FR, ar-SA and the invariant culture on the test thread and with CRLF line ends; a German log (outcome taken from the errors); a killed build (projects seen until then, no timings); WPF temporary projects folded into their owner; each rule firing on the numbers it names and staying silent otherwise; history (limit, corrupt file, which earlier run is compared: only one that loaded the same projects, whatever their order, and none stored before runs had a key for them); comparisons of builds with more targets than a stored run keeps (60): two identical runs show no change, a target that appeared or went away is still listed with the least it can have changed (a name missing from a cut list took at most the cut's time, shown as "≤ 910 ms", never as no time), the report right after a build and the same report reopened from history list the same changes, and a run stored before cuts were recorded is read as cut at its fastest target; the comparison; text and CSV export. Through `BuildService`: a normal build receives exactly the arguments and environment they did before; only the first build of a timed run gets the logger; a cancelled timed build is reported as cancelled; and a real timed `dotnet build` of a project in a folder with a space, twice, reads Built then Up to date. With the hook line in `RunProcessAsync` disabled, the four `BuildService` cases fail |
| `BuildInsightsShellTests` (Shell) | Compiled only; CI is their first run. Four cases: a timed build runs the normal build's arguments plus the logger and shows the report (diagnostics, search, copy, CSV, close, temporary log deleted); a normal **Build** before and after a timed one passes no extra arguments; a cancelled timed build shows what it saw and says it did not finish; the history lists the earlier run and the report compares with it |

**The logs the tests read are real.** Each was written by `dotnet build` 10.0.405 here: one project and two projects (first build, up to date, failed), a German build (`DOTNET_CLI_UI_LANGUAGE=de`), a build over a minute (a target running `sleep 62`), a build killed after 12 seconds, and a `dotnet new wpf` project with `EnableWindowsTargeting` (first and up to date). Only the build folder was replaced by `/home/dev/src`. They are in `tests/WpfStudio.Core.Tests/Build/Insights/Data` with a `.txt` extension because the repository ignores `*.log`.

**Checked by reading.** Every `StaticResource` in `BuildInsightsOverlay.xaml` (`OverlayCard`, `IconButton`, `QuietButton`, `AccentButton`, `Caption`, `SectionLabel`, `BooleanToVisibility`, `Presence`) exists in `Resources/StudioTheme.xaml`; every `DynamicResource` brush is in `Services/Palette.cs`; every icon (`Gauge`, `Close`, `Copy`, `Save`, `Info`) is in `Controls/Glyph.cs`; read-only sources are bound one way. The overlay is hosted in `MainWindow.xaml` like the file group picker and hides the designer's native preview while open.

What the numbers cannot say: project times are MSBuild's inclusive times, which include waiting for referenced projects; target and task times are summed over all projects; there are no times per analyzer or source generator (a binary log would have them, and was not used because reading one needs MSBuild's own libraries); a cancelled or killed build writes no performance summary, so its report has projects and diagnostics but no times; and whether the compiler ran although no input changed cannot be told from this log, so no rule says so.

Not validated, for a Windows machine:

- The overlay as it looks in both themes, its tabs, sorting, the history list, Esc and focus, and **Copy as text** and **Save as CSV…** in the real application.
- A timed build of a large solution and of a .NET Framework project, and whether `VSLANG` keeps Visual Studio's MSBuild in English on a machine with another language.
- A temporary folder whose path contains `;`, which would end the logger's parameters early.

## CI passes on windows-latest (2026-11-23)

From PR #53 on, every CI run on `windows-latest` failed or was cancelled. Each failing case was traced on the runner, and each fix removes its cause. Where the product was wrong, the product changed. Where a test assumed something the runner does not give it, the test changed. No case was skipped, disabled or quarantined, and no assertion was loosened. Where a test waited a fixed time for something asynchronous, or did not wait at all, it now waits for that thing itself:
- the debugger output buffer's post (was 150 ms);
- the command palette's symbol results (was 400 ms);
- the live-editing fixture's dispatcher block (was 1.5 s);
- the disconnect's restore (was read at once).

One deadline grew, the rejected attach's, from 1 s to 30 s, and the test gained a bound of 15 s on the answer.

**This entry was not produced on the Windows workstation the rest of this record describes.** The changes were written in a Linux container with .NET SDK 10.0.404. There the whole solution compiles with `EnableWindowsTargeting`, and the CodeAssist suite and the two new WorkspaceClient cases run natively. Every Windows result is from GitHub's runners:
- Windows Server 2025, image windows-2025-vs2026 20261116.315;
- elevated as `runneradmin`;
- a 1024x768 desktop at 96 DPI and 4 logical processors;
- either an AMD EPYC 7763 (AVX2 only) or an AVX-512 CPU: AMD EPYC 9V45 or 9V74, or Intel Xeon 6973P-C, Platinum 8370C or Platinum 8573C.

Temporary workflows did the tracing. They applied instrumentation from a patch at build time, so no committed product file carried it. They repeated the affected suites and printed each failure's trace, and they are removed again. The Release workflow now runs the tests as CI does, on the larger desktop and one suite at a time, before it packages.

| Case | Failed | Cause, as traced | Fix |
| --- | --- | --- | --- |
| `ShellSmokeTests` (Install button outside the Packages pane) | every run | The runner's 1024x768 desktop capped the default 1480x940 window at 1044x788, its maximum track size. That left the Packages document 309 px tall, and its details card scrolled the Install button out of view | CI sets a 1920x1080 desktop first (`tools/Set-DesktopSize.ps1`). The test now says when the desktop capped the window |
| `TerminalRenderingTests.RendererInitializationFailure…` (40 s timeout) | every run | WebView2 ignored `WEBVIEW2_BROWSER_EXECUTABLE_FOLDER` on the runner. With it set to an empty folder, the installed 157.0.4341.46 was still found and loaded, in 5 of 5 traced runs, also with the test alone | The empty folder goes to `CreateAsync`'s own `browserExecutableFolder` parameter, through an internal `TerminalSurface.BrowserExecutableFolder` |
| `GoldenParityTests.TransformerLinesAndTheirGateMatchTraining` | about half the runs, depending on the CPU | 4.0.0's int8 weights made ONNX Runtime saturate pairs of products on CPUs without VNNI, and add them exactly with VNNI or AMX (reproduced: -1.92897 with saturation emulated, -1.96196 exact). Its AVX2 and AVX-512 float kernels also decode 2 of 129 hidden lines differently | The weights are stored as uint8 (`tools/unsign_int8_weights.py`), which is exact on every CPU. golden.json keeps a 4.0.0 record for AVX-512 and one for AVX2, at the same 1e-3 tolerance |
| `DebugSessionTests.ARejectedAttach…` | 1 run | A rejected attach was reported only once configuration stopped waiting for an `initialized` event that never comes. In WpfStudio that took 20 s. In the test it took the 1 s deadline, which also had to cover starting the adapter (traced: the rejection surfaced at 1010–1764 ms) | Configuration stops when the start request fails. The test allows 30 s and requires the answer within 15 |
| `DebuggerOutputTests` (two cases) | 2 runs | The buffer posts from a thread-pool timer 50 ms after an append, and the tests waited a fixed 150 ms (traced: one post arrived 510 ms late) | The tests wait for the post |
| `XamlResourceEditorTests.ClosedDictionaryDiskChanges…` | 3 of 6 Shell runs | One write and its time stamp reached the source watcher as three notifications, 1 ms apart. The later ones cancelled the test's refresh and made its completion stale | The test observes only a refresh that no resource change overtook |
| `ProjectXamlPartialCoverageTests.WatchedModelChange…` | 2 of 6 Shell runs (8 in 20 on the workstation, PR #52) | One write reached the watcher as two notifications, and the second cancelled the refresh's scan before its own request was scheduled. The scheduler also cancelled before moving the generation on, and under its lock, so `RefreshAsync` saw the cancelled scan as current and returned with the change unread | `RefreshAsync` scans again when its scan was superseded with nothing newer scheduled. The scheduler moves the generation on first and cancels outside its lock, with a new case that fails on the old order |
| `XamlLiveFieldShellTests.CustomControlModelChanges…` | CI runs 5 and 6: line 154 (the model's own diagnostics empty) and line 164 (expected 1, actual 2) | A resend of unchanged text, by the project XAML scan or by an editor analysis, was cancelled while the worker had it. `WorkspaceClient` then forgot the document's accepted text, so its next update of that same text announced a change. For the model's C#, that was a second `CSharpModelChanged` (line 164). For the page's XAML, it was a `NameProjectionChanged`, on which every C# editor clears its diagnostics and analyzes again, superseding the model's own refresh (line 154) | A failed resend of the accepted text keeps it accepted. A failed request with other text still forgets it. Two `WorkspaceClientNotificationTests` cases hold a request in a stand-in worker until it is cancelled, and fail on the old client with line 164's numbers |
| `LiveEditingLifetimeTests` (two cases) | 1 run | A fixed 1.5 s dispatcher block ran out before the agent read the disconnect. The disconnect's restore is asynchronous | The block lasts until the agent unloads, and the test waits for the restore |
| `CommandPaletteViewModelTests.SymbolMode…` | 1 traced run | The palette asks for symbols from a 150 ms thread-pool timer, and the test allowed a fixed 400 ms while every test class was starting | The test waits for the results, up to 10 s |
| `TerminalIntegrationTests.UnicodeAndControlC…` and `TerminalTaskTests.OutputKeepsFlowing…` | 2 of 12 traced Runtime runs (92d6be7's message counts one) | `ConPtySession.DisposeAsync` closed its output `FileStream` while the reader thread was inside `Read`. A close between `FileStream`'s closed check and the `CanRead` check in `BufferedFileStreamStrategy.ReadSpan` throws `NotSupportedException`, which the reader did not expect. The traced stack shows exactly that throw, rethrown by `DisposeAsync` | The streams are closed only after the reader and writer have stopped |
| `DebuggerIntegrationTests.LaunchRealWpfDispatcher…` (net8, net9) | 3 runs on this branch (CI runs 12 and 14, and a traced run) | `configurationDone` answered E_FAIL. netcoredbg gives a launched program a fixed 5 s to start its runtime (`startupWaitTimeout`). For net8 and net9 the launch can be that runtime's first start in the job. Traced in 29 runs, first starts took 1–1.4 s and later ones 0.07–0.3 s | The test runs the built fixture once before debugging it |
| `ThemeTests.ApplyingOwnsThePaletteAndNotifies` and `CompositionTests.EveryRegistration…` (from PR #67) | main's CI run 19 and this pull request's runs 20 and 21 | PR #67's `MemoryLeakAndSamplerTests` creates the process's one `Application` on its own STA thread. Any later test that resolves the real `ThemeService` touched that Application's windows from the wrong thread | `ThemeService` applies the palette on the Application's thread: at once when called there, as WpfStudio always does, and otherwise posted to it (`Dispatcher.Invoke` is banned, A9) |
| `MemoryLeakAndSamplerTests.ShellViewModelUnsubscribes…` (from PR #67) | every run | The project-refresh debouncer it reads exists only once a loaded workspace's project files change with automatic refresh on. The test loaded no workspace, and `ShellTestContext` turns automatic refresh off | The test loads a workspace, turns refresh on with an hour's pause, and announces a change. The assertions are unchanged |
| `MemoryProfilerViewModelTests.TheTimelineSamplesOnlyWhileWatched…` (from PR #67) | main's CI run 19 | The one-second timer started before the first sample, which PR #67 moved off the UI thread. When that sample was slow, a second sample followed at once | The interval starts after the first sample. The test sets the internal `SampleInterval` long, so it counts only the sample each start takes |

| Run | Code | Result |
| --- | --- | --- |
| CI run 15 ([45194537971](https://github.com/coltonspears/WpfStudio/actions/runs/45194537971)), AMD EPYC 9V45 (AVX-512 with VNNI) | 6486831, every fix but the two WorkspaceClient ones | Passed: 3,341 cases in the 12 suites, 0 failed, 1 skipped (`PinnedSdk8Tests`, which needs `WPFSTUDIO_DOTNET8_ROOT` and is skipped by design). Tests took 14.5 minutes |
| CI run 16 ([45200209812](https://github.com/coltonspears/WpfStudio/actions/runs/45200209812)), AMD EPYC 7763 (AVX2 only) | b73e6f8, the branch with every fix | Passed: 3,343 cases, 0 failed, 1 skipped (the same). The 2 new WorkspaceClient cases are among them, and the CodeAssist suite compared with the AVX2 record. Tests took 22.5 minutes |
| This pull request's CI run 22 ([45421264554](https://github.com/coltonspears/WpfStudio/actions/runs/45421264554)), AMD EPYC 9V45 | 985d9f1 merged with main at 5053d3c (PR #67, 0.1.4) | Passed: 3,452 cases, 0 failed, 1 skipped (`PinnedSdk8Tests`). main alone failed 8 in its run 19: the 5 of this branch's cases it lacked the fixes for, and the 3 from PR #67 above |
| A traced copy of CI, the whole solution with `-m:1` | 3f43984 with the tracing patch | Passed: every suite, 0 failed. Every real debugger launch answered `configurationDone` within 1.1 s |
| The Runtime suite 28 times on 8 runners (EPYC 7763, 9V45, 9V74, Xeon Platinum 8370C), with and without the larger desktop | 9d07a99 and 3f43984 with the tracing patch | 2 failures, both the ConPTY teardown, in the first 12 runs, before its fix. 0 failures in the 16 runs after it |
| The two WorkspaceClient cases, natively on Linux | 80182cb and b73e6f8 | Fail on the old client ("Expected: 1, Actual: 2"), pass 5 runs of 5 with the fix |
| `GoldenParityTests` with .NET told to ignore AVX-512 (`DOTNET_EnableAVX512=0`) on an AVX-512 machine | 8bb1414 | Picks the AVX2 record and fails with run 10's numbers swapped, as it should |

Not validated:
- Two causes are inferred from code and timings, not caught in a trace. One is the cancelled resend behind both `XamlLiveFieldShellTests` failures: the new WorkspaceClient cases reproduce the mechanism, not the Shell runs. The other is the cold runtime start behind the debugger launch. The commit that first fixed the C# half (80182cb) cites PR #65 for these failures; they were CI runs 5 (PR #53) and 6 (main).
- WpfStudio keeps netcoredbg's 5-second limit. A user's first debug launch on a runtime that has not run since the machine started can still fail with "Failed command 'configurationDone' : 0x80004005", which does not say why. (PR #67, merged afterwards, ends the adapter's whole process tree when a launch fails, so the program no longer keeps running without the debugger.)
- `TerminalRenderingTests.BundledXtermRendersRealConPtyOutputAndSurvivesReparenting` ran out of its 25 s for the `FLOW_1000` render once (CI run 14) and not in the later runs. It was not looked into.
- `DebuggerWatchTests.OverlappingRefreshesOfOneFrame…` still waits a fixed 150 ms before checking the refreshed values. It never failed, but it could fail the way `DebuggerOutputTests` did.
- `XamlLiveFieldShellTests` and the ConPTY teardown were not run on a workstation. No case was run outside GitHub's runners except the CodeAssist suite and the two WorkspaceClient cases.

## Several startup projects (2026-12-17)

**Run in a Linux container with the .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: the launch set editor was not opened, the startup dropdown was not clicked, and no program was started.**

- `WpfStudio.Core.Tests`: the 12 new cases in `LaunchSetTests` ran natively and passed. They cover entries keeping their order with new runnable projects listed after them as None, a project that is gone kept and marked missing (and refused if set to start), backslashes and duplicates in a hand-edited set, the one-debugger rule naming the projects set to Start, a set that starts nothing, what Run and Debug start from a set, moving entries, the name an unnamed set gets, and `launch-sets.json`: a round trip per workspace that leaves other workspaces' sets alone, replacing a set of the same name, deleting the chosen set, an unreadable or hand-edited file, and concurrent saves.
- `WpfStudio.Shell.Tests`: 8 new cases in `LaunchSetShellTests` compile and were not run. They cover choosing **Several projects…** in the startup dropdown (the dropdown keeps showing what Run starts), the editor's rows, launch profiles read from `launchSettings.json` (an IIS Express profile left out), moving rows, saving under a name and showing it in the dropdown, leaving the set by choosing one project and opening it again; the one-debugger rule in the editor and again at start; Run building once and starting each entry in order through a recording fake of the run plumbing, Output prefixes, the "still running" status when one exits, and the toolbar's Stop and Stop debugging ending the others; Start debugging putting the debugger on the Start entry and running the others without it; Start debugging handing F5 back once the set has started, so a paused program can be continued, with a second F5 leaving the others running and Cancel running operation ending them; an editor with no saved set starting from the startup project, offering each framework of a multi-target project, and deleting the chosen set; and Run without a chosen set taking the ordinary path.
- `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors.
- Checked by reading: every style, brush, converter, glyph and attached property the editor's XAML uses exists in `StudioTheme.xaml` or `Controls`; every binding names a public member of `LaunchSetsViewModel` or `LaunchSetRowViewModel`, and the only two-way bindings are to settable properties.

Not validated:
- Anything on Windows: the editor's layout over the window in both themes, keyboard focus and Esc, the designer preview staying hidden while it is open, and the startup dropdown showing the set's name and putting its selection back after **Several projects…** opens the editor.
- Real programs: building a set through a temporary solution filter, starting two or more projects at once with `dotnet` and with a legacy .NET Framework project, Stop ending them all, Restart debugging (Ctrl+Shift+F5) starting the set again, and the debugger attached to the Start entry of a set.
- Finding the target frameworks of multi-target projects in the background while the editor is open.

## Project properties and launch profiles (2026-12-17)

**Run in a Linux container with the .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: the properties overlay was not opened, clicked or looked at.**

- `WpfStudio.Core.Tests`: the 73 new cases in `ProjectPropertyDocumentTests`, `LaunchSettingsDocumentTests` and `ProjectPropertyRulesTests` ran natively and passed. They cover editing an SDK-style and a legacy project file as text (a value updated in place, added to the right group with the file's indentation and newline, removed with its line, escaped), leaving conditioned, `Choose`, multi-line and commented declarations alone, a byte order mark and CRLF kept, `Directory.Build.props` values reported as inherited, `TargetFramework` and `TargetFrameworks` swapped as one change, `Verify` catching a change outside the intended properties, a `TargetFrameworks` from `Directory.Build.props` shown read-only, and launchSettings.json profiles added, copied, renamed, deleted, reordered and edited with comments and unknown keys kept, while a profile nobody changed, and each unchanged value of a changed one, keeps its bytes. They also cover the value rules, the framework and language-version lists, and the publish command line.
- `VerifiedFileWriter` (refusing a file changed on disk since it was read, writing atomically, reading back and restoring the previous bytes) is covered through the view-model tests only, which were compiled and not run.
- `WpfStudio.App`, `WpfStudio.Shell.Tests` (9 new view-model cases with a fake host and a temporary project) and `WpfStudio.App.Tests` (the shell smoke test now opens CounterApp's properties, screenshots each page as `project-properties-<page>.png`, closes and checks the project file is unchanged) build with 0 warnings and 0 errors. Neither test project was run.
- The XAML was checked by reading it: every style, glyph, converter and attached property it uses exists in the app's resources.

Not validated:
- Any of it on Windows: the overlay's layout, the framework checklist popup, editable combo boxes, Alt+Enter from the editor and Solution Explorer, the change review over the overlay, and the designer preview staying hidden while it is open.
- Applying a change to a real project and building it afterwards, and the run toolbar picking up changed launch profiles.
- Publish in the terminal, the SDK and reference-assembly discovery (`dotnet --list-sdks` and the Reference Assemblies folder) and the startup-object search.

## Publish and publish profiles (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405, building with `-p:EnableWindowsTargeting=true`. No WPF code ran, no window was opened, and no real `dotnet publish` ran: every test that publishes uses a fake runner.

| Check | Result |
| --- | --- |
| `WpfStudio.Core`, `WpfStudio.Workspace`, `WpfStudio.App`, `WpfStudio.Core.Tests` and `WpfStudio.Shell.Tests` build | 0 warnings, 0 errors |
| Core: `PublishRulesTests`, `PublishCommandLineTests`, `PublishProfilesTests`, `PublishFolderSafetyTests`, `PublishSummaryTests` (every refused combination with its control, single file picking win-x64, WPF and Windows Forms trimming, .NET Framework limits, arguments with and without a profile, quoting of paths with spaces, a Visual Studio folder profile written back with a comment, an unknown element, the declaration, CRLF and the byte order mark kept, LF kept, new profiles read back, unsupported publish methods, each delete-first refusal: project folder, a folder holding it, a drive root, the user's profile, `.git`, links, files no publish wrote; deleting only confirmed files and stopping when the folder changed) | 58 passed |
| Shell: `PublishViewModelTests` (12 cases against a fake host and runner: single file picks a runtime, a WPF project cannot be trimmed, the command shown is the one run, a profile used and saved back, Save as, an unsupported profile, a failed publish with its errors and Show in Problems, no publish while a build runs, delete-first listing and waiting, refusing, and keeping the files) | Builds. Also ran on Linux by compiling the same file against the built `WpfStudio.dll` in a scratch net10.0 test project: 12 passed. Not run in `WpfStudio.Shell.Tests` itself, which needs Windows |

Checked by reading: every style, brush, converter and glyph the overlay uses exists in `StudioTheme.xaml` and `Glyph.cs`; every binding names a public member of `PublishViewModel`, with read-only values bound one way; the overlay host in `MainWindow.xaml` is built only when first opened, like its neighbours; the busy bar is created only while publishing.

Not validated:
- Any of it on Windows: the overlay's layout, its combo boxes and checks, Escape, the busy bar, and Open folder.
- A real `dotnet publish` of a WPF project from the dialog: framework-dependent, self-contained, single file with compression, ReadyToRun, a Visual Studio-written profile, and Cancel part-way.
- Visual Studio opening a profile saved here, and the SDK honouring a profile's runtime and self-contained settings with `-p:PublishProfile=`.
- Delete-first against a real earlier publish, a junction inside the folder, and a folder on another drive.

Review of the pull request found these, each fixed with a test that fails without the fix:
- A successful publish recorded every file left in its folder as its own, so a file the user kept there (say `orders.db`) could be deleted by the next publish with **Delete existing files first**. The folder is now read inside the operation just before the publish, and a file counts as the publish's only when it is new or its size or last write time changed, or an earlier publish wrote it and it is still there (`PublishOwnership`, `PublishOwnershipTests`, 8 cases, 3 failing when every file is owned; and a Shell case, failing against the old dialog). If the folder cannot be read first, nothing new is recorded. The result card now counts the files the publish wrote and says how many others the folder holds.
- Only links inside the output folder were refused; an output folder that was itself a junction or symbolic link, or lay below one, was read through it, so the checks on the typed path (the project folder, the guarded folders) could be passed while the files deleted were somewhere else. Now a folder that is a link, or has a link anywhere above it, is refused when the plan is made and again just before deleting. Refusing was chosen over resolving the real path: .NET resolves one link but not a chain of folders above it, and a refusal cannot be got wrong. Two cases with real symbolic links (the output folder a link; a folder above it a link to a guarded folder) fail against the old code. A folder synchronised by OneDrive may carry the same mark and is then refused too.
- For a project that declares a `RuntimeIdentifier`, saving Portable into a profile removed the profile's runtime, so the project's runtime applied again and the dialog read the profile back as that runtime. Portable is now written as an empty `<RuntimeIdentifier></RuntimeIdentifier>`, which the profile sets over the project's value, and read back as Portable; with no runtime in the project the element is still removed. Before saving, the command clears the runtime with `-p:RuntimeIdentifier=`; after, the profile does and the command passes nothing, so the two agree. Two cases fail against the old code; with the three new cases, the Core publish tests are 71 and pass. The Shell file gained one case, 13 in all, which passed in the scratch project.

## Versions, releases and Check for updates (2026-11-23)

WpfStudio has a version, `Version.props` (0.1.0 to start), which every project under `src/` takes and **Help > About** shows. Three workflows were added: **CI** builds and tests every pull request on `windows-latest`; **Version** raises the version each time a pull request merges into `main` (patch, or minor or major by label); **Release**, run by hand, publishes both portable packages and their SHA-256 hashes as a GitHub release. **Help > Check for updates** opens a new **Updates** page of the About overlay, which offers the newest release, downloads and verifies it, closes WpfStudio after asking about unsaved work, and lets the downloaded package replace the installed files and start it again; a failure undoes every change. See [Versions, releases and updates](docs/releasing.md).

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. The solution was compiled there with .NET SDK 10.0.404 and `EnableWindowsTargeting`. No WPF code ran, and none of the workflows has run on GitHub.

| Check | Result |
| --- | --- |
| Whole solution, every project and target framework including net48 | 0 warnings, 0 errors. The Updates page and the Help menu item compile to BAML, which checks their types, members and bindable properties but not their resource keys |
| Core suite, natively on Linux | 614 of 634 passed. The 36 new cases all pass (38 after the review fixes below): version order as Semantic Versioning gives it, GitHub's latest-release answer read (assets still uploading skipped, `sha256:` digests, the request's headers and no sign-in), 404 as no release, the rate limit, a 502, unreadable JSON and a tag that is no version explained, release notes as plain text, the package marker and bad ones, the check for each case (no release, same, older, newer, other kind of package, built from source, unknown version), download, verification and unpacking with stale updates removed, `SHA256SUMS.txt` when GitHub lists no hash, refusal of a wrong hash, of no hash before anything is downloaded, of the other kind of package, of a package without marker or executable and of a non-zip with nothing left behind, applying with unrelated files kept and old ones backed up, a file that cannot be replaced and a cancellation each leaving the previous files byte for byte, refusals of incomplete packages and overlapping folders, waiting for a process, and the command lines between the three processes. The 20 others are the scaffolding (7), task file (7) and XAML build lease (6) cases that need Windows, as in the previous entries |
| The same suite with the rollback disabled, then with the hash comparison disabled | 3 of the new cases fail each time, as they should |
| The Updates page's view model, compiled from its source file with CommunityToolkit.Mvvm, Core and the contracts, and run on Linux | 6 of 6, in 8 runs out of 8 (8 of 8 after the review fixes): available, downloaded, ready and restart asked for (automatically after the download, then on **Restart to update** without a second download); no release and up to date; a build from source pointed at the release page; a failed check and a refused download explained and tried again; a download cancelled under way with nothing left behind; and the status line and cleanup after an update |
| New Shell cases | Compiled, not run: 5 in `UpdateShellTests` (with the review fixes) (the page and the native preview, restart only once unsaved work is settled and with the right command line, an update that cannot start reported while WpfStudio still closes, the status after an update), and the About overlay added to the designer overlay case |
| `tools/Get-Version.ps1` and `tools/Bump-Version.ps1` on PowerShell 7.6 | Patch, minor and major raises with the rest of the file unchanged; a malformed file and an unknown part exit 1 |
| The Version workflow's script, wrapped as GitHub's `pwsh` shell wraps it, against a local bare repository | Another merge pushed between checkout and push: the push was refused, the script started again from the new `main` and pushed 0.1.0 → 0.2.0 (`version:minor`) on top; no label raised the patch; a push that kept failing exited 1 |
| The Release workflow's version step, run the same way with a stand-in `gh` | With nothing released it outputs `0.1.0` and `v0.1.0`; when a release of that name exists it stops with that reason and outputs nothing |
| Workflows | actionlint 1.7.12: no findings. Their inputs were checked against the `action.yml` of `actions/checkout@v7`, `actions/setup-dotnet@v6` (which installs the newest 10.0.4xx for `global.json`'s `latestPatch`) and `actions/upload-artifact@v7` |
| `tools/Publish.ps1` | On PowerShell 7.6, called with the options the release workflow passes, it gets past its parameters and stops at the missing debugger as it should, and an invalid `-ReleaseRepository` is refused. The marker as it writes it for both kinds of package, without a byte order mark. Publishing itself needs Windows and was not run |
| GitHub | The latest-release endpoint for this repository, asked as the feed asks, answers 404 because nothing is released yet, which the page shows as "No release has been published yet" |
| Product version | WpfStudio.Core's generated attributes read `0.1.0.0` and `0.1.0+<commit>`; the CounterApp sample keeps the SDK's `1.0.0.0` |

Not validated, and to be checked on Windows before this is relied on: the three workflows on GitHub (the first CI run shows whether every suite passes on `windows-latest`, whose installed software differs from this workstation's); `Publish.ps1` producing both zips with their markers; the Updates page as drawn, in both themes, and the Help menu item; the 4 Shell cases; `--apply-update` replacing a real package, including moving files a lingering worker still has open, the 30-second retry, the undo when a file is held open, and the **Updating WpfStudio** window; the session coming back after the restart; the check for other WpfStudio windows; and requests through a proxy. [Checking a release by hand](docs/releasing.md#checking-a-release-by-hand) lists the steps.

Reviewing the change found five faults before it was committed: `Publish.ps1`'s new parameter was first named `-Repository`, which in PowerShell is the same variable as the script's own `$repository` (the source folder), so every publish would have stopped on its second line; an undo after the copy of a file new to the package was cut short would have left the partial file behind; a second WpfStudio window running from the same folder would have had its files replaced under it; a closing WpfStudio that never exited would have been started a second time; and the About overlay, which now holds the update's buttons, did not hide the designer's native preview as the other overlays do.

The pull request's automated review (Codex) found two more, both confirmed in the code and fixed with a case each that fails without the fix: the next start deleted `.update-backup` whole, including the backup of an update whose undo could not put every file back, which the failure message named as the only copy, so now only backups a completed update marked are deleted; and another window's start or download removed a download a first window held ready, after which **Restart to update** would close the session and fail, so a window now holds its update's folder with an exclusive `.in-use` file (taken over by the installing package once the window has closed), and a restart whose download is gone offers to download again without closing.

A review comment on the pull request asked for six more, all done: the package marker is read as text, so a byte order mark (which Windows PowerShell 5.1 writes) no longer makes it unreadable, and `Publish.ps1` writes it without one; `docs/releasing.md` is copied into the package, since the README links it; `SHA256SUMS.txt` is read no further than its 64 KB limit; a release page that is not HTTPS is replaced by the repository's releases page; copying each file and the undo's moves now wait out a file held open, as moving the originals already did, while a failure that waiting cannot cure, such as a full disk, is no longer retried; and closing WpfStudio stops a check or download under way. The marker and page cases fail without their fixes. The retries can only be seen with Windows' file locking and were not exercised.

The first CI run on `windows-latest` (image windows-2025-vs2026, .NET SDK 10.0.404) failed 220 of 3,357 cases in 9 of the 12 suites, none of them in code this change touches:
- **169 Workspace cases: CS1705.** Six test helpers compiled against the newest Windows Desktop reference pack, and the runner also has .NET 11's. They now take the pack of the running .NET. With the 10.0.15 and 11.0.0 packs installed side by side in the Linux container, the old helpers fail exactly those 169 of 256 cases and the new one passes all 256.
- **14 .NET Framework preview cases: "Could not connect to the pipe because it was not owned by the current user".** The .NET Framework preview host owned its pipe by the token's user, but .NET's `CurrentUserOnly` check compares the token's default owner (read from `ValidateRemotePipeUser` and `NamedPipeServerStream.Create` in the Windows `System.IO.Pipes` 10.0.15). For an elevated administrator, as on the runner, that owner is the Administrators group. The host now owns its pipe as .NET does, so an elevated WpfStudio can preview .NET Framework projects too.
- **About 36 cases: preview, worker, inspection, LocalDB, terminal and file-watcher timeouts, and the shell render budget (6.8 s against 5 s).** All twelve suites ran at once on four cores. CI now runs them one at a time (`-m:1`).
- **1 CodeAssist case.** `GoldenParityTests.TransformerLinesAndTheirGateMatchTraining` matched every line, but the gate's `log_probability` came out as -1.9620 where training recorded -1.9290, against a tolerance of 0.001. The 4.0.0 line model is int8-quantized (`MatMulInteger`, `DynamicQuantizeLinear`), and ONNX Runtime's integer kernels give different sums on CPUs with and without AVX-512 VNNI. Left as it is: whether to widen the tolerance or record goldens per CPU is a decision about the gate.

## Code metrics and hotspots (2026-12-17)

**Code > Code metrics…** (and the command palette) opens an overlay that measures the whole solution, one project or the C# file in the editor when **Calculate** is pressed, in the language worker with Roslyn (`WorkspaceEngine.Metrics.cs`, one new request after the outline request). It shows a virtualized, sortable tree-table of projects, namespaces, types and members with the maintainability index and its band (a shape and a colour), cyclomatic complexity, depth of inheritance, class coupling, lines of source and lines of executable code, a search by name, editable thresholds remembered per workspace with **Only show what needs attention**, **Enter** or a double-click to open a declaration, **Copy as text** and **Save as CSV…**. A **Hotspots** tab multiplies complexity by the number of commits that changed the file in a chosen period, read with one `git log --name-only` of the repository and parsed in Core. Nothing runs until it is asked for.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. It was compiled there with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not the overlay, and not the Shell suite.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, with the projects it references, and `WpfStudio.Shell.Tests` | 0 warnings, 0 errors. The overlay compiles to BAML, which checks its types, members and bindable properties but not its resource keys |
| The 21 new Core cases, natively on Linux (only these; the rest of the suite was not run) | 21 of 21. `CodeMetricTreeTests` (18): the maintainability index formula against 6 hand-worked values (an empty member, one decision, `a + 1`, 4 lines, a large member, one below zero), the bands at 100, 20, 19, 10, 9 and 0, rounded averages and an empty set being 100, a tree of two namespaces added up by hand (complexity and executable lines summed with the type's own, maintainability the rounded average of the children, depth the maximum, coupling the distinct union), an empty project, thresholds and their reasons, the hotspot ranking, and the text and CSV exports. `CodeMetricGitLogTests` (3): a real temporary repository at a path with a space, holding `Sub Dir/My File.cs`, `Ünïcode.cs` and `Old.cs`, a branch merged with `--no-ff`, and commit dates given with time-zone offsets, read through `git log -z` and checked against Unix times, both parsed whole and streamed: the 12-month period without the merge or the older file, all time, a file outside the repository finding nothing, and the periods as months before a time with an offset, written to Git in UTC |
| The 39 new Workspace cases, natively on Linux (only these; the rest of the suite was not run) | 39 of 39. `CodeMetricCalculatorTests` (38): 25 one-construct cases worked by hand (an empty method, `if`, `if`/`else`, `else if`, `case` labels with `default`, a pattern `case` with `when`, `&&`, `||`, `&` on `bool` not counted, `?:`, `??`, `??=`, `?.`, `for`, `foreach` and a deconstructing `foreach`, `while`, `do`, two `catch` clauses, `finally` not counted, a switch expression with a discard arm, `is` not counted, a local function, an expression lambda and a block lambda), and 13 facts: executable lines, an expression-bodied member's line and Halstead volume, accessors with initializers belonging to the type, field initializers' decisions, partial types across files, nested types' lines not counted twice, depth for classes, records, record structs, structs, interfaces, enums and delegates, coupling without keyword types or the type itself (with `int?`, a generic and the called members' types), generated files left out, one file alone, member names as C# writes them, a file's top-level statements with a local function measured as one member of `Program` (complexity 5 and 6 executable lines, counted by hand), and a file with top-level statements and a type, with a `partial class Program` in another file, reporting both. `CodeMetricsIntegrationTests` (1): a real language worker on a restored SDK project, with the request's generation echoed, an unsaved buffer measured in place of the file with a file scope, generated files counted as left out, and an unknown project refused |
| Mutations | With the `catch` and `?.` decisions and the `<auto-generated>` check removed, 4 Workspace cases fail; with the top-level statements not measured, both of their cases fail; with the Git parser's handling of the line break after a commit header removed, 4 Core cases fail. Both were restored |
| New Shell cases | Compiled, not run: 12 in `CodeMetricsViewModelTests` against a fake shell host, worker and Git (nothing measured before Calculate and the tree adding up; sorting, the attention filter, saved thresholds and search; thresholds read without being saved again; opening a row and toggling a namespace; the file scope; Cancel keeping what was measured; the "not a Git repository" message and Git not read before Calculate; the hotspot ranking for members and types, its caching, copy and open; going back to a period while another period's read is held, and that read answering late, keeping the chosen period's ranking; copying filtered rows; a workspace change dropping results), and one through `ShellTestContext` (the palette entry, and the message without a solution) |
| XAML, checked by reading | Every resource key the overlay uses (`OverlayCard`, `IconButton`, `AccentButton`, `QuietButton`, `Caption`, `Segment`, `TreeExpander`, `BooleanToVisibility`, `Presence`, `Not`, the theme brushes and the icons `Gauge`, `Close`, `Play`, `Stop`, `Copy`, `Save`, `Warning`, `Package` and the symbol glyphs) exists in the application's dictionaries; every binding path exists on the view models |

Definitions used, and where they knowingly differ from Visual Studio's code metrics:
- **Cyclomatic complexity**: 1 for each method, constructor, operator and accessor (an expression-bodied property is 1), plus 1 for each `if` (an `else if` is another `if`), `case` label other than `default` (pattern labels count, `when` does not add), switch expression arm other than a discard without `when`, `for`, `foreach`, `while`, `do`, `catch`, `&&`, `||`, `?:`, `??`, `??=` and `?.`. Lambdas and local functions add their decisions to the member that contains them. Visual Studio also counts `&` and `|` on `bool` and `default` clauses, and does not count `catch`; `is` patterns with `and`/`or` are not counted here.
- **Lines of executable code**: distinct lines on which a statement starts (not blocks, empty statements or local function declarations), expression bodies, lambda expression bodies and constructor initializers. Field and property initializers and a primary constructor's base arguments belong to the type. Visual Studio counts IL-based or operation-based lines and can differ by a line or two.
- **Lines of source**: the lines a declaration spans, attributes included, documentation comments not; a type is the sum of its partial declarations without the lines of its nested types.
- **Maintainability index**: max(0, (171 − 5.2 ln V − 0.23 CC − 16.2 ln L) × 100 / 171), with L the executable lines and V the Halstead volume N·log2(n) over the member's tokens (identifiers and literals are operands; other tokens except braces, `;`, `,`, `)` and `]` are operators); a logarithm of less than 1 counts as 0, and the result is rounded half away from zero. Visual Studio computes the volume from operations, so the index can differ by a few points. Bands: 20 and over good, 10 to 19 moderate, under 10 poor.
- **Adding up**: complexity and executable lines are summed (a type's own plus its members'), the maintainability index is the rounded average of the direct children (a type without members is 100), depth is the maximum and coupling the distinct union.
- **Class coupling**: the distinct named types written in a member, the types of its expressions and the types that declare the members it calls, generic definitions and their type arguments, and tuple element types; not C# keyword types, `ValueType`, the type itself, type parameters, error types or anonymous types, and `Nullable<T>` counts as `T`, where Visual Studio likely counts `Nullable`.
- **Depth of inheritance**: for classes and records, the base classes up to and including `object` (a class with no base is 1); blank for structs, enums, interfaces and delegates.
- A file's top-level statements, with the local functions among them, are one member named `<top-level statements>` of the `Program` class the compiler generates (merged with a `partial class Program` declared elsewhere), measured like a method.
- Fields are not rows, where Visual Studio lists them. Partial methods and properties are measured at their implementation. Generated code (`*.g.cs`, `*.g.i.cs`, `*.Designer.cs`, `*.generated.cs`, `<auto-generated>` headers, `generated_code = true`, files in `obj`) is left out and counted in the status line.
- **Needs attention**: a member with complexity at or above the complexity threshold (15 by default, 2 to 500), or a member or type with a maintainability index below the maintainability threshold (20 by default, 1 to 100).
- **Hotspots**: score = complexity × commits that changed the file in the period (3, 6 or 12 months or all time, by committer date), merges excluded, renames not followed, a partial type by the file of its first declaration, scores of 0 left out, at most 1,000 rows.

Not validated, and to be checked on Windows before this is relied on: the overlay as drawn, in both themes, with its marks, number boxes and progress bar; sorting by clicking a column header; the tree's keyboard (Left, Right, Enter) and virtualization with tens of thousands of rows, including how long filtering takes then; the menu item and palette entry opening it and the designer preview staying hidden; the 13 Shell cases; Git on Windows paths (drive letter casing, `subst` and mapped drives, symbolic links, paths `git rev-parse --show-toplevel` spells differently from the project's); the time a real solution takes to measure; the CSV picker and the clipboard; and thresholds surviving a restart.

## Find unused XAML (2026-12-17)

**WPF > Find unused XAML…** opens a new **Cleanup** tab in WPF Explorer. The language worker reads every evaluated XAML file of the solution (open editors first, then disk) and the C# of every project, follows merged dictionaries across projects by pack URI and relative `Source`, and reports six kinds of finding: StaticResource lookups that will fail at run time, unused resources, dictionaries nothing merges, keys hidden by another declaration in the same set of merged dictionaries, unused `x:Name` values, and unused namespace aliases (the same rule as XAMLNS001). Each is Certain or Likely with its reason. **Remove…** goes through the existing change review, **Ignore** is kept per workspace, and **Copy report** and **Export…** write Markdown and JSON. Hard-coded values that could be resources and view model members no binding uses were not built.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. It was compiled there with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not the new tab, and not the Shell suite.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, with the projects it references | 0 warnings, 0 errors. The new view compiles to BAML, which checks its types, members and bindable properties but not its resource keys |
| `WpfStudio.Workspace.Tests` and `WpfStudio.Shell.Tests` | Both compile with 0 warnings, 0 errors |
| The 28 new Workspace cases, natively on Linux (only these; the rest of the suite was not run) | 28 of 28. `XamlCleanupIntegrationTests` (2): the request through a real language worker on restored SDK projects, with an unused brush Certain, an unused name, an unused alias, a key declared nowhere Likely, a key and a name C# mentions left alone, the removal span applied, an unsaved buffer used in place of the file, and an unknown project refused; and a XAML file in the project folder that no item includes making every unused resource and name Likely with no removal. `XamlCleanupAnalyzerTests` (23): unused keys with shadowing, uses through pack URIs into another project, libraries no project references and theme dictionaries only Likely, an unmerged dictionary reported once instead of each of its keys, forward references, keys only in a dictionary merged later and keys declared nowhere, hidden duplicates and when an identical copy may be removed (never every copy, when two scopes merge the same dictionaries in opposite orders), whitespace inside values and text making copies different, a hidden copy Likely and not removable when a project was not evaluated, a file does not parse, or C# names the key or the dictionary, a key C# reaches through `nameof` or a constant left alone, Likely unused resources and names in an incomplete analysis offered with no removal, names inside a control template left alone, unused names, unused aliases, an unreadable file making every finding Likely, a project scope that still counts uses from other projects, and removals that keep the formatting around them. `XamlCleanupReportTests` (3): the Markdown and JSON reports and the ignore key |
| New Shell cases | Compiled, not run: 6 in `XamlCleanupViewModelTests` against a fake shell (the summary and what was not read, ignored findings hidden and remembered, one reviewed edit for the selection, refusal of a file that changed since the analysis, a declined review keeping the findings, a workspace change stopping a run under way; and, within those, every read and review of a Remove run inside the release that closes files nobody kept open, applied, declined or refused, with the review's warning always naming what no analysis can see) |
| 2,000 files | A generated solution of 2,001 XAML files (an application merging 50 theme dictionaries of 80 resources each, and 1,950 windows with 20 named buttons each) and 1,950 C# files, analyzed in memory on 4 cores: 2.2 s and 2.9 s in two runs, including the first JIT compilation, for 5,000 findings (the cap; about 37,000 names are unused). Reading the files from disk and the request to the worker are not included |
| XAML, checked by reading | Every resource key the new view uses (`IconButton`, `QuietButton`, `AccentButton`, `Caption`, `Badge`, `CodeFont`, `BooleanToVisibility`, `Presence`, `FileIconKind` and the theme brushes) exists in the application's dictionaries; every binding path exists on the view model, and none binds TwoWay to a read-only property |

What the analysis does not see, and says so in the tab and in every removal's review: resources used only from another solution, keys built by joining strings, and lookups by reflection. A file it could not read or parse, a project it could not evaluate, and a XAML file in a project folder that no item includes make every unused resource and name Likely, and Likely findings of these kinds offer no removal. A key or name that any C# file mentions, in a string or as an identifier, is not reported. Names inside a control template are not reported. `BasedOn` chains, `ComponentResourceKey`, `x:Type` keys and dictionaries with code-behind are not judged.

Not validated, and to be checked on Windows before this is relied on: the Cleanup tab as drawn, in both themes, with its grouping and virtualization; the menu item selecting the tab; **Remove…** through the real change review and the editor; ignore lists surviving a restart; the export file picker and the clipboard; the 6 Shell cases; and the analysis on a real solution, including how long reading 2,000 files from disk takes in the worker.

## Named window layouts (2026-12-17)

**View > Layout** gains **Save layout as…**, an **Apply layout** submenu (one item per layout, the first nine numbered) and **Manage layouts…** (rename, delete, reorder), and the command palette lists the same. Default, Debugging and Focus are built in; Debugging and Focus are made from the default arrangement when first used. **Settings > Appearance** has three rules: while debugging (Debugging by default), while running tests and when a XAML file is active (both off). A rule's layout replaces the arrangement while it applies; when it stops, the earlier arrangement returns and the rule's layout keeps what was changed meanwhile. The layouts reuse the window's own AvalonDock XML serialisation and restore path; applying one keeps the open document tabs, their order and splits, and puts the keyboard back on the tab it was on.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. It was compiled there with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, not the menu, the overlay or the settings page, and not the Shell or App suites.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, with the projects it references | 0 warnings, 0 errors. The overlay and the settings view compile to BAML, which checks their types, members and bindable properties but not their resource keys |
| `WpfStudio.Core.Tests`, `WpfStudio.Shell.Tests` and `WpfStudio.App.Tests` | All three compile with 0 warnings, 0 errors |
| The 12 new Core cases, natively on Linux (only `WindowLayoutTests`; the rest of the suite was not run) | 12 of 12: names (cleaning, problems, a free name), the rule decision (debugging before tests before XAML, an off or missing rule falling through), rule defaults and their JSON, the store (built-in layouts on a fresh folder with nothing written, save, replace, rename keeping rules, refusals for built-in layouts and names in use, delete turning its rule off, reorder, reading back in a new store, a damaged index and one naming files outside its folder), file names, and the XML edits: applying keeps the session's tabs, order, splits and floating editors with the layout's tool panes once each; tools docked among documents and extra splits; Focus hiding every pane with the pane it came from; Debugging selecting the Debugger and giving it room; refusing what is not a layout. Two cases were seen to fail with the code they cover disabled |
| New Shell cases | Compiled, not run: 4 in `WindowLayoutShellTests` against a fake window (save as and apply round-trip pane visibility and keep the tabs, Default refused, an existing name replaced only after asking; debugging shows the Debugging layout and its end brings back the earlier arrangement with the change made meanwhile saved into Debugging, and a rule turned off does not switch; a deleted layout leaves the rules' dropdowns and its rule stops switching, built-in layouts cannot be deleted or renamed, reorder; rename keeps the rule and refuses a name in use) |
| New App smoke step | Compiled, not run: `VerifyWindowLayoutsAsync` in the main smoke test, in the real window: Focus hides every pane with the tabs and the active editor unchanged, a saved layout brings its panes back with the same Problems view, and a debug session (its flag set directly) shows the Debugging layout and returns to the arrangement before it |
| XAML, checked by reading | Every resource key the new views use (`OverlayCard`, `IconButton`, `AccentButton`, `Caption`, `Card`, `SectionLabel`, `BooleanToVisibility`, `Presence`, `OverlayBrush`, `AccentBrush`, `DangerBrush`) exists in the application's dictionaries; icons `Sidebar`, `Close`, `Save`, `Trash`, `ArrowUp`, `ArrowDown` exist; every binding path exists on its view model, and none binds TwoWay to a read-only property. The manage list is inside a collapsed template, so it is built only when Manage layouts opens |

Not validated, and to be checked on Windows before this is relied on: that AvalonDock 5 restores each applied arrangement as the XML edits intend (hidden panes coming back where they were, empty pane groups collapsing in Focus, no pane placed twice); that switching layouts keeps the native child windows of the retained panes (preview, terminal) alive, as Restore and Reset do today; how long a switch takes with many tabs open, since editor tabs are re-created by the docking window as they are by Reset; the overlay and the settings page as drawn in both themes; the Apply layout submenu filling when first opened; the 4 Shell cases and the App smoke step.

## Structured inputs in place of free-text prompts (2026-11-17)

Several settings were typed into one-line prompts or plain text boxes whose syntax lived in the prompt's message. Breakpoint conditions, hit counts (`5`, `>=5`, `%5`) and tracepoint messages were three separate prompts; adding files to a file group asked for a name with the existing groups listed in the message; a task's environment was a multi-line `NAME=value` box; numbers were text boxes; attaching the debugger asked for a process ID. They are now a breakpoint settings form (a comparison list and a number for the hit count, insert buttons and a preview for the message, a sentence saying what the breakpoint will do), a file group picker that lists the groups, name and value rows, a number box with spin buttons that keeps a value inside its range, and a process list.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. The solution was compiled there with .NET SDK 10.0.404 and `EnableWindowsTargeting`. No WPF code ran: not the application, not the new views, and not the Shell or Runtime suites.

| Check | Result |
| --- | --- |
| Whole solution, every project and target framework including net48 | 0 warnings, 0 errors. The new views compile to BAML, which checks their types, members and bindable properties but not their resource keys |
| Core suite, natively on Linux | 460 of 480 passed. The 4 new cases write each kind of hit count back in the form it is read in. The 20 others are the scaffolding, task file and XAML build lease cases that need Windows, as in the previous entries |
| The settings form, the group picker and the process list, compiled from their own source files with CommunityToolkit.Mvvm and the contracts, and run on Linux | 52 checks passed: the form's sentence for each combination, a part turning on when it is edited and not when the form is filled, what is saved for a part that is off, refusal of an empty condition or message, an unreadable stored hit count named, the message preview for keywords, expressions, `{{ }}`, an unclosed brace and a lone `$`; the picker's rows and their counts, the group used last chosen again, typing a name choosing a new group without moving the caret, refusal of a new group with no name; and the real process list sorted by name, without this process, holding a process started for the check |
| New and changed Shell and Runtime cases | Compiled, not run: the form through the shell from the editor commands and from the debugger's list, the picker through the workbench host, environment rows into a task draft, the designer's native preview hidden while either new form is open, and the process list on Windows |

Not validated, and to be checked on Windows before this is relied on: every new view as drawn (the settings form, the group picker, the environment rows, the debugger's process list and breakpoint columns), the number box (typing, spin buttons, arrow keys, the wheel, commit on Enter and on leaving it, clamping), focus moving into each form when it opens and Enter and Esc there, the insert buttons placing text at the caret, both themes, and the Shell and Runtime suites.

## Insert control and more New WPF item templates (2026-12-17)

**WPF > Insert control…** (also in the command palette and under **MVVM** in a XAML editor's context menu) opens an overlay that lists WPF controls in six categories, the project's own controls and six layout patterns, ranked with the recently used first, with the XAML each will insert beside the list. **Enter** writes it at the caret as a snippet session, or as text with its first value selected when no editor shows the document. Binding names come from XAML binding completion, asked on a copy of the text with a probe element at the caret. **New WPF item** gained Window, Page, Custom control (with `Themes/Generic.xaml` and `ThemeInfo`), Attached property, Behavior and View + plain view model.

**This entry was not produced on the Windows workstation the rest of this record describes.** It was written and checked in a Linux container with .NET SDK 10.0.405 and `-p:EnableWindowsTargeting=true`, with no Windows machine and no Wine. No WPF code ran: not the application, not the overlay, not the New WPF item form, and not the Shell suite.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Core`, `WpfStudio.Core.Tests` and `WpfStudio.Shell.Tests` | 0 warnings, 0 errors. The new overlay compiles to BAML, which checks its types and members but not its resource keys |
| `XamlToolboxTests` (Core), natively on Linux | 32 of 32: every catalog entry is a snippet with one caret whose preview is well-formed XML; bindings named from view model members (collection, text, command, busy flag, selected item, DataGrid columns from an item's properties) and placeholders otherwise; the caret classified in content, start tags, attribute values (also inside a markup extension and after a quoted `>`), end tags, comments, outside the root and in property elements; the one-child note for Border, Button text and a Window with resources; plain text indented to the caret line with CRLF kept and the first value selected; an element after text on the line starting a line of its own one level in, with tabs; the indentation unit from element lines only; xmlns prefixes reused, `local` for the file's own namespace, numbered when taken, aligned with the root's declarations; ranking with recent entries first; the recent list written, reloaded, capped at 20 and a damaged file read as empty; project controls from user control XAML and element classes, without windows, abstract classes or other projects |
| `XamlToolboxScaffoldTests` (Core), natively on Linux | 6 of 6: the new templates well-formed; a style merged into an existing `Generic.xaml` with a new prefix and its CRLF line breaks kept, and a second style for the same control refused; `ThemeInfo` with a generic location of `None` switched to `SourceAssembly`; the template order; and, through `ScaffoldingService.CreateAsync` with a real MSBuild evaluation of a `net10.0` project, a custom control creating `Controls/Gauge.cs`, `Themes/Generic.xaml` and `ThemeInfo.cs` (a `ThemeInfo` under `obj` ignored), then merging into an existing dictionary and switching an `AssemblyInfo.cs`; a behavior refused without its package (and accepted with it in any letter case); a plain view model with nullable annotations; a name collision and a keyword refused |
| The tests above against changed code | With the caret line's indentation dropped and the `bin`/`obj` skip removed, 3 of these cases failed as expected; the code was then restored |
| `ScaffoldingRegressionTests`, `StructuredInputTests` and the evaluation time-out case (Core), after `ScaffoldProjectContext` started reading `Nullable` and the behaviors package | 60 of 60 |
| `XamlToolboxShellTests` (Shell) | Compiled, not run: 6 cases. The overlay through the shell command filtering, inserting a StackPanel at the caret with its indentation and CRLF, selecting its first value, closing and lifting the designer suppression, and listing it first next time from the saved file; a caret in an attribute value or moved into a start tag inserting nothing with the reason in the status bar; a C# file refused; a project control getting `xmlns:controls` aligned on the root and the one-child note for a Border; the snippet path through a real `EditorSurface` indenting after an open tag in one undo step; New WPF item's list refreshed when the form opens |
| XAML, checked by reading | The overlay's keys (`OverlayCard`, `Badge`, `KeyCaps`, `ToKeyCaps`, `SectionLabel`, `CodeFont`, `BooleanToVisibility`, `Presence`) exist in `StudioTheme.xaml` with the theme brushes it uses; its glyphs (`Search`, `Grid`, `Input`, `List`, `Text`, `More`, `Shape`, `Markup`, `Layers`) and the new templates' glyphs exist; every binding names a public member of its view model, and the preview binds OneWay to a read-only property. `NewItemOverlay.xaml` binds `SelectedValue` to `SelectedScaffoldKind` through `SelectedValuePath="Kind"` |

Not validated, and to be checked on Windows before this is relied on: the overlay as drawn in both themes, its group headings and keyboard use (focus in the search box, arrows, Enter, Esc, a click inserting); the snippet session's fields after an insert in the real window; the context menu entry reaching the shell; binding names from a real language worker (the probe relies on binding completion's "Type Owner.Name" descriptions); the New WPF item form with eleven templates, its scrolling and the disabled Behavior row; and every new template building in a WPF project (the Core scaffolding tests that build projects need Windows, as before).

## XAML and its preview in one tab (2026-12-17)

A XAML file of a project in the workspace can show its live preview beside its markup in the same tab (**Split** on the editor's toolbar, **View > Split XAML and preview** or Shift+F7). The editor stays the same element while the preview is added and removed; which files are split, and how, is kept per workspace in the profile.

This was built in a Linux container with .NET SDK 10.0.405 and `-p:EnableWindowsTargeting=true`; no WPF code ran.

- `SplitViewBookTests` (Core) checks how splits are remembered: the last layout used for new splits, ratios kept between 0.15 and 0.85, files trimmed to 300, a split folded side not carried to the next file, and "split every XAML file". 18 of 18 cases passed.
- `SplitDesignerTests` (Shell) toggles a split, reopens a workspace and finds it split again, checks that only the split on screen renders, that interacting in one view leaves the other alone, that the designer pane taking another file releases the split, and that a C# tab or a XAML file outside the workspace's projects cannot split, and that a folded or hidden split stops rendering edits while a preview the designer pane opened goes on. The seven tests compile here; they were not run.
- `ShellSmokeTests` opens MainWindow.xaml of CounterApp split side by side and stacked, writes `split-designer-side-by-side.png` and `split-designer-stacked.png` to `artifacts/screenshots`, and checks that the editor keeps its text and fills the tab when the split is closed. It compiles here; it was not run.
- The XAML was checked by reading: every resource key it uses exists in the theme.
- The App, Core, Shell and App test projects built with 0 warnings and 0 errors.

Not validated: nothing was seen on screen. The splitter, folded sides, the toolbar's menu, interaction inside the split and the zoom and pan of its canvas have not been tried by hand, and the Shell and window tests have not run.

## Clipboard history and Paste as (2026-12-17)

**Edit > Paste from history…** (Ctrl+Shift+V) lists the last 30 copies and cuts made in the editors and pastes one as a single undo step; **Edit > Paste as** converts the clipboard's text to the three C# string forms, C# classes for a JSON sample, XML-escaped text, comments, or a solution path. Copies are seen by one class handler for `DataObject.CopyingEvent` on AvalonEdit's `TextArea`, registered when the shell is created; the editor control was not changed. The history is kept in memory only.

Written and checked in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`, not on Windows. No WPF code ran: not the picker, the menu, the key binding, the class handler on a real copy, nor the Shell tests.

- `ClipboardHistoryStoreTests` and `PasteAsTests` (Core), natively on Linux: 86 of 86 passed. They cover the history's rules (newest first, 30 kept, a repeated copy moved to the front, empty and oversized copies refused, the clipboard's own text listed first only when the history lacks it), the list's summaries, and every conversion. Each C# literal, for 13 samples (quotes, backslashes, control characters, line breaks, Unicode line separators, emoji, braces, runs of four quotes, quotes at either end), is parsed by the C# compiler's own parser and must hold exactly the clipboard's text; XML escapes and comments are parsed by `XElement`. Plain, whole-line and column pastes, tabs counted by visual column, usings added at the top, and paths as C# strings and pack URIs are checked against expected text. Three of them failed as expected with the raw string's quote counting and the history's limit broken on purpose. A column copy pasted at the document's very end keeps its lines in order as the editor applies the edits, and usings inside `#if` blocks are neither counted nor joined; both tests failed with those fixes removed.
- `ClipboardHistoryShellTests` (Shell), 13 tests through a real `EditorSurface` and the fake clipboard: two copies and a paste of the older one as one undo step that also goes on the clipboard, a paste over a selection, the number keys, filter, delete and clear, the clipboard's own text first, an oversized copy not kept, a whole-line copy, Paste as C# string and raw string, JSON as classes with the using it needs, no JSON classes pasted when the caret moved while they were generated, and the refusals. They compile here; they were not run.
- `WpfStudio.App`, `WpfStudio.Core.Tests` and `WpfStudio.Shell.Tests` built with 0 warnings and 0 errors.
- Checked by reading: every resource key, brush, converter, glyph name and binding path in the new overlay, the menu items and the overlay host; that nothing in the window or the editor already handled Ctrl+Shift+V.

Not validated, and to be checked on Windows: the picker as drawn in both themes; focus moving into the filter when it opens and back to the editor after a paste or Esc; the number keys and Delete in the filter box; the menu items enabled only in the files they suit; the class handler seeing real Copy, Cut and whole-line copies (including from a floating document window) and finding the file through the editor; a column copy pasted from the picker into the real editor; and the Shell tests above.

## DevOps workbench for Azure DevOps and GitHub (2026-11-17)

**Tools > DevOps** works with the pull requests, work items and pipelines of the Git pane's repository on Azure DevOps (Services and Server) and GitHub (and Enterprise Server), where it is Issues and Actions. It signs in with what Git Credential Manager already keeps for the remote, or with a personal access token saved encrypted for the Windows account, and builds on the Git pane for checkout, publishing and branches. See [DevOps workbench](docs/devops.md).

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine available. The solution was compiled there with .NET SDK 10.0.404 and `EnableWindowsTargeting`. The workbench's views ran on the .NET 10 Windows desktop runtime under Wine 9.0 with a virtual display, with free fonts renamed to the families the theme asks for, because WPF ends the process when no font it knows is installed. No Azure DevOps organization or GitHub repository was contacted: the providers were checked against a scripted HTTP service and the views against a scripted provider. Nothing here ran on Windows or with physical input, and the application itself was never started.

| Check | Result |
| --- | --- |
| Whole solution, every project and target framework including net48 | 0 warnings, 0 errors |
| Core suite, natively on Linux | 574 of 594 passed. The 20 others are the 20 the previous entry lists as needing Windows (XAML build leases, scaffolded WPF projects built with `dotnet`, Windows task paths); none is a DevOps case. The 118 new cases all pass |
| Azure DevOps, 60 cases: 34 for addresses and 26 for the provider against a scripted service | Remotes of every form (cloud, `visualstudio.com`, Server collections, HTTPS and SSH, `_git/_optimized`), the hosts a token may go to, Basic for a PAT and Bearer for an Entra token, `api-version` 7.1 and 7.0 for Server, `$top` and `$skip` written as Azure DevOps expects, a sign-in page and a 401 with a dead token read as a refused token and a 401 with a live one as a missing scope named as on the token page, pull request lists and mapping, threads without system or deleted comments, the newest status per context, enabled policies, iteration changes over two pages, blobs, a binary file, completion that names the source commit it was shown and refuses a newer one, votes, replies, thread status, auto-complete, work item lists in WIQL with quoted paths, saved and tree queries, relations with titles, branch and pull request links, conflict-safe updates that test the revision, HTML-encoded comments, runs filtered to the repository, timelines, logs, queueing, cancelling, retrying, approvals, scope probes that change nothing, and a redirect to another origin made without the token |
| GitHub provider, 28 cases against a scripted service | github.com and Enterprise Server targets, headers, lists filtered by author and reviewer, merged and closed, forks, review votes, a request for changes that needs a comment, merging and deleting the branch, files and both versions at the merge base, drafts through GraphQL, issues without pull requests, Actions runs, jobs and steps, a job log whose redirect to storage carries no token, 401, rate limits, a 404 on a private repository, `Link` pagination, and classic and fine-grained token access |
| Shared text and timeline, 30 cases | WIQL quoting, HTML to plain text without script, branch name templates and slugs, work item mentions apart from branch names, titles from branch names, log formatting, Markdown export, timeline nesting with hoisted phases and orphans, the first failed step |
| New Git service methods against real Git 2.43 and local bare remotes, on Linux | 16 of 16: the snapshot's remote name, upstream and commits ahead, commit subjects against a remote target, publishing a branch with its upstream, an invalid branch name refused, checking out a pull request's branch to track it and switching to it again, a fork's request fetched from `refs/pull/42/head` into `pr/42` without an upstream, a refspec with a destination refused, a dirty working tree refused, and a token read from a credential helper for its host and none for another, without prompting |
| The real DevOps views on Wine, against a scripted provider for Azure DevOps and for GitHub | 40 of 40 checks and no WPF binding or resource errors: signed out, then signed in with Git's credential, each tab loaded, the Git pane's pull request badge, a file's diff, a work item, a failed run opened on its failed step with its log, a run's actions available, resolve actions only on Azure DevOps, the access list, the create form with its target, and the four orderings the pull request's review found (below), which failed 5 of these checks on the code first pushed. Screenshots are in `docs/images/devops` |
| Shell cases for the workbench | 15 new cases compile with the suite; they create Git repositories and so were not run on Wine, where the earlier entries found Git unavailable |

Not validated, and to be checked on Windows before this is relied on: the 15 shell cases; any request to a real Azure DevOps organization, Azure DevOps Server or GitHub (the REST shapes follow the services' documentation and the Azure DevOps extension the workbench is modelled on); Git Credential Manager's tokens and its sign-in window; Windows data protection of saved tokens; the docking of the new document tab and its restored layout; and the menus, toolbar button and command palette entries.

Writing the cases found four faults: Azure DevOps query names such as `$top` were percent-encoded, a branch link's own slashes (`GBfeature%2F7-login`) were split as path separators, list items in descriptions came out double-spaced, and a number at the start of a pull request title (`2-step login`) was read as a work item. Loading the real views found four more: a run's actions stayed disabled after a run was selected, **Run** had no pipeline unless one was picked from the pipelines list, each comment offered both Resolve and a disabled Reactivate, and a request's review state was shown twice in its list entry. Reading the failure paths found four: a rejected token pasted while signed in signed the workbench out, a pull request list that came back empty left the previous request's details on screen, a saved token this Windows account cannot decrypt stopped the connection with advice to sign out where no Sign out was offered, and a damaged `devops.json` could not be replaced because saving read it first.

Review of the pull request found four more, each reproduced on Wine before it was fixed. A sign-in still being looked up when the solution closed or the remote changed finished into the new state and showed the previous repository as connected, because only a connection that got as far as signing in cancelled the one before. Refreshing a work item list kept the selected item but not its details, so a change refused for an old revision could not succeed after the refresh its message asked for. Work item types read for one service were offered for the next, so an Azure DevOps project could be sent GitHub's `Issue`. And opening another pipeline's runs left the previous run's timeline read and live refresh going, which could put that run back under the new pipeline's heading. GitGuardian also flagged the made-up token in the shape of an Entra token that a provider case used; the case now assembles it when it runs.

After `main` gained the API client and **Settings > Network**, the branch was merged with it, and the DevOps workbench's requests now go through that proxy as the API client's do. On the merged code the whole solution built with 0 warnings and 0 errors, the Core suite gave the same 574 of 594, the Api suite passed 104 of 104, and the 40 view checks on Wine passed again with no binding or resource errors. No request went through a proxy: the DevOps requests going through a real one is not validated. Reading `main`'s smoke test for the merge showed that the App suite's list of retained panes had never been given the DevOps pane, so that case would have failed on Windows; it now lists it, and a shell case checks the pane's view model and title.

## Edit a copy of a template or style (2026-12-17)

**Edit a copy of the template…** and **Edit a copy of the style…** (Ctrl+. on a control's start tag, the WPF menu, the command palette) copy the default template or style of one of WPF's own controls from a chosen theme into a resource dictionary and point the element at it, through one reviewed change.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine, with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the theme dictionaries, `XamlWriter`, the overlay or the Shell suite.

| Check | Result |
| --- | --- |
| `WpfStudio.Core`, `WpfStudio.App`, `WpfStudio.Core.Tests` and `WpfStudio.Shell.Tests` | 0 warnings, 0 errors |
| New Core cases (`TemplateCopyMarkupTests`, `TemplateCopyPlannerTests`), natively on Linux | 18 of 18 passed: the element at the caret (property elements, content and malformed XAML refused, project types told apart), keys suggested and checked (an implicit style written with another prefix counts), `XamlWriter` output for Aero2's Button template, Button style and ComboBox template rewritten to the file's prefixes (`x` under another name, the core library as `mscorlib`, an existing `System.Runtime` declaration reused, a theme chrome namespace added with a note and renamed where its prefix is taken, names inside values renamed with it, a file whose default namespace is not WPF's), the edits compared whole: `<Window.Resources>` created before the content, an existing dictionary appended to, the element's own resources with a `DynamicResource`, a `<Button.Template>` removed, App.xaml's dictionary after its merged ones with the declaration on its root and the view changed in the same set, a dictionary entry inserted before the entry that uses it, CRLF kept, an empty self-closing dictionary opened, a duplicate key and an unreadable file refused. The `XamlWriter` output was written by hand from the Aero2 templates, not captured on Windows. Six of these cases failed on the first version of the planner (the copy lost its first line's indentation) and passed once it was fixed. The rest of the Core suite was not run |
| New Shell cases (`TemplateCopyTests`) | Compiled, not run: the Button template read from Aero2 on an STA thread that is not the caller's and that ends, a ComboBox style, which elements resolve to WPF controls, the overlay refusing a duplicate key and a style for every control in the element's own resources, and the copy plus the button's `Template` applied through the change review and reverted by one undo |
| The new XAML (overlay, its host in the main window, two WPF menu items) | Read: every resource key, converter, icon and binding path exists, and no two-way binding goes to a read-only property |

Not validated, and to be checked on Windows before this is relied on: loading the theme dictionaries by pack URI from a worker thread and what `XamlWriter` writes for them (the order of attributes, `xml:space`, whether expression mode keeps every `DynamicResource`), whether every control's copy builds in a real project (the ComboBox's `SystemDropShadowChrome` needs `PresentationFramework.Aero2`), the overlay as drawn, Ctrl+. and the context menu listing the two commands, going to the copy in App.xaml, and the Shell suite.

## .resx table editor and Move to resource (2026-12-17)

A `.resx` opens as a table of its names, neutral text, one column per culture file and comments, editing the open documents' text so undo, saving and autosave keep working. Saving regenerates the strongly typed `Designer.cs` in Visual Studio's format (without asking only when the project names the generator or the class is the editor's own untouched output; otherwise after a review), a `.resx` without one can get a class, and **Move to resource** turns a C# string literal or XAML attribute text into a resource and a reference to its property.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine. The App and test projects were compiled there with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, the table, the form or the Shell suite.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Core.Tests` and `WpfStudio.Shell.Tests` | 0 warnings, 0 errors |
| New Core cases, natively on Linux | 77 of 77 passed: reading `.resx` files (comments, CDATA, entities, `xml:space`, empty elements, file references, types), splicing values, comments, new, renamed, duplicated and removed entries without touching other text, culture discovery, name checks and suggestions, the generated class compared byte for byte with whole internal and public files in Visual Studio's format (written by hand from that format, not produced by Visual Studio here), regenerating unchanged text, keeping a file's header, long strings cut as Visual Studio cuts them, string literals and attribute text found at the caret (and interpolated, raw and markup extension text refused), the C# and XAML rewrites, reading a project's generator items, when a save may replace the class without asking (a hand-edited class, another generator's output, the editor's own untouched output, a project that names the generator), XAML attribute text read as the XML parser reads it, control characters and lone surrogates refused, and the prefix for a new xmlns kept clear of prefixes nested elements declare. The rest of the Core suite was not run |
| New Shell cases | Compiled, not run: a table edit changing the document and undo restoring it, adding a language, saving the `.resx` regenerating `Designer.cs`, a hand-edited `Designer.cs` shown for review and kept when the review is declined, and moving a C# string to a resource through the form and the change review |
| The new XAML (table, form, context bar chip, menu items) | Read: every resource key, icon, converter and binding path exists, and no two-way binding goes to a read-only property |

Not validated, and to be checked on Windows before this is relied on: the table as drawn and edited (cell editing, the larger box, Alt+Enter, the missing-translation colour, both themes, scrolling a large file), the culture list, culture files opening as background tabs, the regenerated class on a real project build, the C# rename offered after renaming a resource, Ctrl+. in C#, the XAML path end to end, and the Shell suite.

## gRPC in the API client (2026-12-17)

Checked in a Linux container with the .NET SDK 10.0.405 and `EnableWindowsTargeting`; WPF did not run, so no window of this feature has been seen.

- `WpfStudio.Api`, `WpfStudio.Api.Tests`, `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors.
- 165 new tests in `WpfStudio.Api.Tests/Grpc` pass, natively on Linux. The codec encodes and decodes 42 sample messages and compares both ways with Google.Protobuf as the reference (every scalar, repeated and packed fields, maps, nested and imported messages, enums by name and number, oneofs, and every well-known type: `Timestamp`, `Duration`, the wrappers, `Empty`, `FieldMask`, `Struct`, `Value`, `ListValue` and `Any`), proto2 required fields and declared defaults, unknown fields counted, and messages for wrong JSON that name the field. `.proto` files load with imports from import folders and beside the file, and a broken one names its file and line. Calls go to a Grpc.AspNetCore server on loopback over HTTP/2 without TLS: unary, server streams message by message, metadata out and headers and trailers back, a non-OK status with its percent-encoded message, gzip, the deadline sent as `grpc-timeout` and enforced, cancellation reaching the server, the reply size limit, server reflection (v1, with the imported file's descriptors), the runner and agent path through `ApiSender.SendAsync`, `grpcurl` export for bash with and without credentials, and proto paths kept relative to the collection's folder. Three of them were seen to fail with the code they test switched off (the oneof check, decoding the status message, relative proto paths). All 537 tests in `WpfStudio.Api.Tests` pass. One existing store test used `Grpc` as a body kind no build knows; it now uses another made-up name.
- Compiled, not run: the six Shell tests in `GrpcApiClientTests` (choosing gRPC sets the method and leaving it goes back to POST, choosing a service fills its methods, choosing a method fills the message and an edited message is kept until Reset message, a client-streaming method turns Send off and says why, a saved request comes back with its service, method, deadline and proto file, a broken `.proto` file names its line).
- Read, not run: every binding path, command, converter, style, icon and resource key in `GrpcRequestView.xaml`, `GrpcStreamView.xaml` and the new parts of `ApiClientPane.xaml`, checked against the view models, `ApiStyles.xaml` and the theme; no two-way binding to a read-only property. Both views are built only when shown, through a `ContentControl` that is collapsed otherwise.

Not validated: any of the new UI on screen, including the method boxes, the source switch, the file lists and the stream list as messages arrive; choosing `.proto` files and import folders through the Windows dialogs, which the Shell tests cannot drive; gRPC over TLS with a real certificate, through a proxy, or against servers other than Grpc.AspNetCore (Go, Java, Envoy, grpc-web gateways); servers that offer only reflection v1alpha; very large descriptor sets.

## GraphQL in the API client (2026-12-17)

Checked in a Linux container with the .NET SDK 10.0.405 and `EnableWindowsTargeting`; WPF did not run, so no window of this feature has been seen.

- `WpfStudio.Api`, `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors.
- 64 new tests in `WpfStudio.Api.Tests` pass (`GraphQLParsingTests`, `GraphQLEditingTests`, `GraphQLBuildingTests`): the lexer (block strings, escapes, comments, bad characters), the tolerant parser on broken input and on every prefix of a document, the standard introspection query against the schema, SDL with descriptions, interfaces, unions, enums, inputs, directives and `extend`, introspection JSON in its three shapes, the messages for a server that wants credentials, answers with HTML or turns introspection off, the schema cache per endpoint (no user name or query string on disk, a damaged file ignored), completion at many caret positions (fields, aliases, arguments, enum values, input fields, variables, fragments, types after `on`, directives, nothing inside strings or comments), validation with positions and "Did you mean", building and removing fields with required arguments as typed variables, placeholder variables, CRLF kept, Prettify (comments kept, idempotent), and `operationName` in the POST body and the GET address against a test server and in the request snapshot. All 317 tests in `WpfStudio.Api.Tests` pass, including the two existing GraphQL body tests.
- Compiled, not run: the seven Shell tests in `GraphQLApiClientTests` (fetching the schema with the request's headers and finding it again in a new session without them on disk, a server with introspection turned off, checks and completion, ticking fields into the query and its variables, the operation sent as `operationName` and kept across a restart, the subscription note and Prettify, the explorer's search and details).
- Read, not run: every binding path, command, converter, style, icon and resource key in `GraphQLBodyView.xaml`, checked against the view models, `ApiStyles.xaml` and the theme.

Not validated: any of the new UI on screen, including the completion popup, the squiggles and their tooltips, the operation list, the explorer's tree and its virtualization; real GraphQL servers (GitHub, Shopify, Hasura, Apollo) and their introspection answers; a schema of thousands of types in the explorer and in completion; loading a schema file through the Windows file dialog, which the Shell tests cannot drive.

## API client, network proxy and C# model generation (2026-11-17)

**Tools > API client** sends HTTP requests Postman-style, keeps them in collections with environments and history, imports OpenAPI 3.0/3.1 and Swagger 2.0 (JSON or YAML) and Postman collections, and generates C# models for System.Text.Json or Newtonsoft.Json with quicktype's options. **Settings > Network** sets the proxy for the API client, ColtonGPT and runtime downloads; a collection or request can choose another.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine available, with .NET SDK 10.0.404 and `EnableWindowsTargeting`. Wine could not be installed in this session, so **no WPF code ran**: the views compile, and were checked by reading, as described below.

| Check | Result |
| --- | --- |
| Whole solution, every project and target framework | 0 warnings, 0 errors |
| Api suite, natively on Linux | 104 of 104. The generated code is compiled with Roslyn at the C# version it was generated for, failing on any warning, for 28 option sets from both OpenAPI schemas and a JSON sample; a sample is read through the generated types and written back unchanged, for both serializers. Requests go to a loopback server: variables, path and query encoding, sign-in, bodies and cookies. A request's own proxy is used; the Settings proxy answers a 407 Basic challenge with the saved credentials; bypass entries and a collection's "no proxy" go direct. OpenAPI 3.1 in YAML, Swagger 2.0 and a Postman v2.1 collection and environment import; exports leave secrets out; stored secrets are unreadable on disk and come back on load |
| Core suite, natively on Linux | 456 of 476, as on the unchanged code: the same 20 need Windows |
| Shell and App test projects | Compile. Not run: they need the Windows desktop runtime. The 8 new `ApiClientTests` cover the address bar and Params table, saving into a new collection, tabs restored with unsaved edits, a failed send kept in history, which proxy a request reports, generating and saving models one file per type, network settings applied at once and restored, and the shell saving them. The smoke test's retained-pane list and the workbench id tests include the new pane |
| New XAML, by script | Every `StaticResource` key resolves to a key the application defines, every implicit style a new style is based on exists, every binding path names a member of the feature's view models, and no binding to a read-only property is two-way |

Review of the pull request found three faults, each now covered by a case that fails without its fix. Numbers and booleans written as strings inside a list or dictionary were given types their converters could not reach, so the generated code could not read its own sample; they now stay strings there. A `required` list in one part of an `allOf` did not reach properties another part declared. And an imported export kept its folders' and requests' ids, so renaming or deleting a request in the copy also changed a tab of the original; imports get new ids, and tabs are matched to requests within their collection. A secret scanner also read two of the tests' stand-in credentials as leaked ones; the tests now make theirs at run time.

Not validated, and to be checked on Windows before this is relied on: the application starting (the API client pane is built when the window loads, as every retained pane is, so a fault in its XAML would show at startup), how the pane, its dialogs, the model generator and the Network page look and behave, data protection of secrets with a real Windows account, the system proxy with automatic configuration scripts, signing in to a proxy as the Windows user, a SOCKS proxy, and large OpenAPI documents.

## Decompiled sources for Go to definition (2026-12-17)

F12, Ctrl+click, Go to implementation and Peek on a type or member declared in an assembly open its top-level type decompiled with ICSharpCode.Decompiler 11.3 into a read-only file in `%LocalAppData%\WpfStudio\GeneratedSources\decompiled\<assembly>\<version>-<module id>\<Namespace.Type>\`, at the declaration. The language worker decompiles; a reference assembly is followed to its implementation in the shared runtime, the package's `lib` folder or the project's `obj` folder, and type forwarders to the assembly that declares the type. Inside a decompiled file, F12 goes on through the decompiler's record of each name.

**This entry was not produced on the Windows workstation the rest of this record describes.** It was written and checked in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, the editor tab or the Shell suite. The language worker, Roslyn, MSBuild and the decompiler did.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Workspace.Tests` and `WpfStudio.Shell.Tests` | 0 warnings, 0 errors |
| `DecompiledSourcesTests`, natively on Linux | 8 of 8: a type of an assembly the test compiles decompiled with bodies, a read-only file and its header, and the positions of a method, property, constructor, nested type, field, generic method and the type, with a missing member falling back to the type; F12 inside the file to a member of the same file, and to `StringBuilder` of another assembly, reported before decompiling; a reference assembly with no implementation decompiled with a note; implementations found for a targeting pack in `shared`, a package's `lib` and a project's `obj/.../ref`, and none for a lone reference assembly; a second request decompiling nothing, also from a new cache on the same folder; a rebuilt assembly getting a new module id, path and decompilation; cancelling before and after decompiling leaving no file; and the least recently used type deleted when the cache is over its size |
| `DecompiledNavigationIntegrationTests`, through the real worker on a restored net10.0 project, natively on Linux | 1 of 1: Go to definition on `Enumerable.Where` finds no source, the decompiled request names `System.Linq.Enumerable` before decompiling, then opens the decompiled implementation from `shared/Microsoft.NETCore.App` (no `throw null` bodies) at `Where`, a second request reuses the file, and F12 on the parameter type in that file opens `IEnumerable<T>` decompiled from the core library. About 12 s, most of it the restore, the load and decompiling `Enumerable` (about 7 s here) |
| `DecompiledNavigationShellTests` | Compiled, not run: F12 on `Where` in the shell opens a read-only `Enumerable [decompiled].cs` tab at `Where`, saving is refused, F12 in it opens `IEnumerable [decompiled].cs`, and Back returns to each in turn |
| Shell hooks | Read: Go to definition, Peek and Go to implementation reach the decompiled file only where they had nowhere to go before, and a newer request cancels an older decompilation |

Not validated, and to be checked on Windows before this is relied on: the Shell case; the tab, its title and the editor's refusal to edit as drawn; the status message while a type decompiles; Peek showing a decompiled declaration; WPF's own assemblies from `Microsoft.WindowsDesktop.App` and a package with `runtimes/win/lib` assets; paths near Windows' 260-character limit (long type names are shortened, the rest is not); two IDE windows sharing the cache; and how long large types take on a desktop machine.

## Language service latency (2026-12-17)

`LanguageLatencyBenchmark` (in the Workspace tests, off unless `WPFSTUDIO_BENCH=1`) opens a solution in a real language worker and sends it what the editor sends while someone types: a buffer synchronization and a completion or signature help request per keystroke, then diagnostics, colouring and hints and CodeLens counts after each pause, plus navigation, XAML requests, project errors after a declaration change in another project, and one large reply. It was run on this repository's own solution (47 projects, 94 XAML files) and profiled with a temporary probe in the worker. Three causes were fixed:

- **XAML member lookup.** `SchemaMembers.Find` listed every member of a type's whole hierarchy to find one name. One scan of the solution's XAML, which every Find References and every CodeLens count makes, called it about 38,000 times for 0.4–0.8 s. It now asks each type for that name only, with the same rules in the same order.
- **Event-handler references in XAML.** Reading them compiles a probe into each file's `x:Class`, which was most of the rest of that scan. The result depends only on the text and the compilation, so it is now kept per compilation, and a file is read again only when its text or its project changes.
- **CodeLens on a file with a `Dispose` method.** A declaration whose reference search does not fit in the 12 s budget was searched for again after every pause, for the whole budget. `EditorViewModel.Dispose` is one: as an implementation of `IDisposable.Dispose` its references are every `Dispose` call in the solution (1,921 locations through 579 symbols; the search took 93 s here). The worker now remembers how long such a search ran and does not start it again with no more time than it had, unless an edit touches the name. The pass stops at that declaration as before, so the lenses, the status and the number counted are the same.

**This entry was not produced on the Windows workstation the rest of this record describes.** It was measured in a Linux container with 4 cores and .NET SDK 10.0.405, with `EnableWindowsTargeting`. No WPF code ran: the worker, Roslyn and MSBuild did. The machine was shared with other jobs that were building at the same time (load average between 2 and 36 over the session), so every figure below is a median, before and after were run back to back in the order before, after, after, before, and both runs of each are shown. Each request ran 6 times; the first is the cold one, and the medians are of the other 5.

| Request | Before (2 runs) | After (2 runs) | Spread after (min–max) | Worker CPU p50, before → after |
| --- | --- | --- | --- | --- |
| Find references, a private method | 1,181 / 1,215 ms | 362 / 346 ms | 336–408 ms | 1,330–1,390 → 460–520 ms |
| Find references, a property used 885 times | 1,205 / 1,186 ms | 375 / 348 ms | 307–385 ms | 1,300–1,320 → 460–480 ms |
| CodeLens counts after an edit, `EditorViewModel.cs` | 13,564 / 13,349 ms | 1,228 / 1,231 ms | 1,016–13,154 ms | 47,360–47,500 → 2,210–2,230 ms |
| XAML diagnostics after an edit, `MainWindow.xaml` binding | 18.0 / 16.8 ms | 12.1 / 12.6 ms | 11.0–16.9 ms | about 20 → 10–20 ms |
| XAML diagnostics after an edit, theme dictionary | 61.3 / 60.6 ms | 52.3 / 54.4 ms | 49.7–63.9 ms | 60 → 50–60 ms |

The Find References figures are for searches with no edit between them. After an edit to a C# file, the XAML of that file's project is read again (67 of the 94 files here belong to the application project) and the rest is not. CodeLens's highest after-figure is the first request after an edit that resets the file's counts: that one still runs the search out, as before. Every result was compared with the unchanged code's, request by request, and was the same apart from the order Roslyn returns references and analyzers return diagnostics in. Earlier pairs on a busier machine gave the same picture: Find References 1,980 → 1,390 ms for the member lookup alone and 785–1,232 → 386–455 ms for the event-handler cache on top of it; CodeLens 13,184–13,211 → 1,709–1,866 ms.

Already fast, unchanged: synchronizing the buffer (1–20 ms), completion resolve (6–8 ms), quick info, go to definition and find implementations (1–2 ms), the outline (6–9 ms), extend selection (4 ms), go to symbol (13–60 ms), formatting (22–31 ms), every XAML request (2–60 ms), checking every project's XAML again (17–19 ms once it has run; about 2.5 s the first time), and serializing a 720 KB colouring reply for a 5,000-line file (18–23 ms).

Measured and left as they are, because the time goes to Roslyn compiling and running analyzers rather than to the worker's own code: completion and signature help in the application project (210–310 ms; most of it is producing the project's compilation after the edit, source generators included), diagnostics after a pause (0.7–0.8 s for the view model, 2.1–2.3 s for a 2,260-line test file, most of it the 520–560 analyzers), colouring and hints for that test file (0.6 s), code actions at the caret (0.3 s), and checking every dependent project after a declaration changes in Contracts (12–17 s).

To run it again: build the Workspace tests, then run `dotnet test tests/WpfStudio.Workspace.Tests --no-build --filter FullyQualifiedName~LanguageLatencyBenchmark` with `WPFSTUDIO_BENCH=1`. `WPFSTUDIO_BENCH_SOLUTION` chooses the solution (by default this repository's; a copy keeps the benchmark's temporary edits out of the working tree), `WPFSTUDIO_BENCH_OUT` the Markdown table (a `.results.json` beside it holds each request's last result, for comparing two builds), `WPFSTUDIO_BENCH_REPS` the repetitions and `WPFSTUDIO_BENCH_ONLY` the blocks (typing, navigation, xaml, errors, payload).

| Check | Result |
| --- | --- |
| Application project and Workspace test project | 0 warnings, 0 errors |
| Test classes of the changed code, natively on Linux, with the Windows Desktop reference pack linked into a copy of the SDK | 560 of 567 passed. The 7 others restore a WPF fixture project with `dotnet` and fail at that step; the same 7 fail on the unchanged code. The classes: the 17 XAML service classes the member lookup reaches, `XamlSymbolIntegrationTests`, `CodeLensIntegrationTests`, `LanguageFeatureWorkerTests` and the new ones |
| New cases | 6. `SchemaMembersFindTests` compares the new lookup with the old listing for every name of every public type in PresentationFramework, PresentationCore and WindowsBase, and for hiding, overloaded adders, getter-only attached members and generic setters. `XamlEventServiceTests` shows that the same text and compilation give the same result object, and that an edited text or a C# edit is read again. `CodeLensBudgetTests` covers when a search that ran out is started again |

Not validated: typing-to-paint, scrolling and editor rendering (no WPF ran), the IDE process's side of each request other than reading one large reply, Windows and its file system, a machine to itself, and solutions other than this one.

Found and not changed: a CodeLens pass stops at the first declaration whose search runs out of the budget, so declarations after it in the same file never get a count. In `EditorViewModel.cs` `Dispose` is the last declaration, so nothing is lost there; in a file with such a member earlier, the lenses after it stay empty. Counting past it would change what the lenses show, so it is left for a change of its own.

## Typing in long C# files and XAML element checks (2026-12-18)

Two changes to the language worker, after the four of "Language worker performance on a large solution" below, on the same synthetic solution and the same harness (`tests/WpfStudio.PerfPass`), in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`) with 4 processors shared with other builds (load average 5 to 7). The unchanged and the changed code ran in turn, A B B A, in separate processes; each cell gives the median of each run's samples after the first, and the bytes allocated, which hardly vary between runs. Every answer of both builds was compared by its digest: all answered the same (14 requests for typing, 12 for XAML). No test asserts a duration.

| Request | Before (A runs) | After (B runs) |
| --- | --- | --- |
| A keystroke typed into a method of the 8,000-line file (new `typing` block: 66 characters, 264 samples a run) | 33.9 / 41.8 ms, 11.8 MB | 2.0 / 2.8 ms, 0.40 MB |
| A keystroke and its undo in the 8,000-line file | 74.9 / 90.0 ms, 24.6 MB | 6.6 / 7.4 ms, 1.55 MB |
| A keystroke in a small file | 0.4 / 0.5 ms, 82 KB | 0.2 / 0.4 ms, 49 KB (time within the noise) |
| XAML diagnostics after an edit, 1,145-line view | 69.6 / 86.3 ms, 74.5 MB | 65.2 / 68.4 ms, 42.7 MB |
| XAML diagnostics after an edit, small view | 10.5 / 11.6 ms, 3.16 MB | 6.5 / 9.9 ms, 2.15 MB |
| XAML completion in a binding path, 1,145-line view | 13.0 / 19.7 ms, 16.9 MB | 7.4 / 7.4 ms, 11.6 MB |
| Check every project's XAML, again | 167.5 / 216.5 ms, 87.6 MB | 198.5 / 150.7 ms, 66.1 MB (time within the noise) |
| Check every project's XAML after one file changed | 217.4 / 240.8 ms, 87.5 MB | 231.8 / 188.0 ms, 66.1 MB (time within the noise) |

The XAML rows compare the build with the first change against the build with both; the typing rows compare the code before either.

- **A keystroke counts what it changed** (`WorkspaceEngine.ChangedNames`). After each keystroke the worker finds the identifiers whose number of uses changed, to know which CodeLens counts are stale. It counted every identifier of the old and the new syntax tree, including those in documentation comments and directives, 45 ms in the 8,000-line file. It now walks both trees together and skips every part the incremental parser reused, which is all of the file except the edited member, so only the changed parts are counted. `PerfPassChangedNamesTests` keeps the old counting as the reference and compares the two on 2,250 seeded random edits of five files (inserts, deletions, pasted lines, edits inside strings, comments and documentation, added and removed members, whole-text replacements; documentation comments, `#if` and `#region`, verbatim, raw and interpolated strings, `@` names, Unicode escapes, a file that does not parse) and on six edge cases; leaving out leading trivia, or taking subtrees of the same length as equal, makes it fail. `ChangedText`, which compares the whole text once per keystroke, takes 8% of what is left and was not changed; Roslyn's incremental parse takes 54%.
- **An element is judged once for whether the markup ignores it** (`XamlSchemaService.IgnoredElement`). Whether an element belongs to a design-time or `mc:Ignorable` namespace was worked out by walking all its ancestors, for every attribute of every element, in each of the five XAML analyzers. The answer is now kept on the parsed element, which belongs to one parse of one text and is never changed after it, so it cannot outlive the text it describes. `PerfPassIgnoredElementTests` compares it with the old walk on every element of the repository's 109 XAML files, asked in random order, and on 600 generated documents with random prefixes, `mc:Ignorable` lists and unclosed elements (more than 1,000 ignored elements); taking only the element itself and not its parents makes it fail.

**First CodeLens count of the 8,000-line file: profiled, not changed.** It took 5.4 to 9.0 s here (median 5.8 s of 7 runs, 1.04 GB allocated) and counts 300 declarations. A median of 3.3 s goes to the XAML scan that every count starts with: 0.1 to 0.3 s comparing closed files with the disk, 0.2 to 0.3 s for resources, and 2.6 to 3.5 s reading the references of 512 XAML files (14,139 references). Over half of that reading is checking event handlers, which compiles one probe per file, and in each probe Roslyn completes the whole project's declarations. Another median 2.5 s goes to the 300 Find References searches: the first takes 0.5 to 0.7 s to build Roslyn's search indexes, and the rest 5.5 ms each. Both scans are kept per compilation for later counts, so only the first count pays. Two changes were tried and dropped. Asking the probe for syntax and method-body errors only, without declaration errors, changed neither time (within the noise) nor allocations (0.5%), because compiling the method bodies completes the same declarations. Searching for several declarations at once would change which declarations are counted when the 12 s budget runs out. No change was found that kept every count while making the first count measurably faster.

**One parse for the five XAML analyzers: not done.** Reading the text (`XamlSyntax.Read`) is about 7% of XAML diagnostics in the profile; event-handler checks take half, most of it the probe compile, and names, bindings and schema checks the rest. Sharing one parse would add an overload to each of the five analyzers, change both callers and save at most about 6%.

- Workspace tests of this change: `PerfPassChangedNamesTests` (7) and `PerfPassIgnoredElementTests` (6) pass, and each failed with its change altered as above. All Workspace test classes named `Xaml*` or `PerfPass*` pass together (975 tests).

Not validated: any of it on Windows, through the named pipe or in the window; typing-to-paint; solutions other than the synthetic one.

## Work per keystroke in large files (2026-12-17)

The path one typed character takes was read end to end, from the editor control's text handlers to everything subscribed to a document change, and every part that is not WPF is now measured by `TypingPathMeasurementTests` in the Core tests: 200 characters typed one at a time in the middle of a 20,000-line C# file (798,692 characters) and of a 5,000-line XAML file (266,214 characters), recording the bytes each part allocates (`GC.GetAllocatedBytesForCurrentThread`) and, for the XAML scans, the characters handed to them. Each part runs as it was (the code is kept in `Typing/Oracles`) and as it is, and the tests assert ceilings on the new figures, never times. `TypingPathEquivalenceTests` compares the old and new code over random texts and edits from a fixed seed, and over every character as part of a XAML name. The typing plans live in the application project; their three plain-text files are linked into the Core tests so that this runs without WPF. `LanguageLatencyBenchmark` above measures the worker's side in time and is unchanged.

**This entry was not produced on the Windows workstation the rest of this record describes.** It was written in a Linux container with 4 cores and .NET SDK 10.0.405, with `EnableWindowsTargeting`, shared with other builds (load average 7 to 15). No WPF code ran: the editor control, its renderers and the view models did not. The byte counts below are exact and repeat from run to run.

| Part of a keystroke | Before | After | Unit |
| --- | --- | --- | --- |
| XAML typing plan for `>` | 1,295,215 | 416 | bytes per keystroke |
| XAML typing plan for `>`, characters handed to scans | 310,850 | 177,653 | characters per keystroke |
| XAML typing plan for a quote, `/` or Enter | 402,668–402,904 | 208–356 | bytes per keystroke |
| Bookmarks following an edit, 5 bookmarks (C#) | 525,560 | 400 | bytes per keystroke |
| Inline hints moved by an edit, 10,000 hints | 480,056 | 0 | bytes per keystroke |
| C# typing plan for `(`, a quote, `}` or Enter | 71,304–71,728 | 464–888 | bytes per keystroke |
| C# typing plan, 200 characters of ordinary code | 3,955 | 59 | bytes per keystroke, on average |
| C# folding, after each pause rather than each keystroke | about 3,615,000 | about 829,000 | bytes per pass |
| The change a keystroke made, for recent places | 0 | 0 | bytes per keystroke |
| Document text, dirty flag and tab title | 88 | 88 | bytes per keystroke |

What changed: the XAML typing plan checks names where they are in the text instead of making a string of each, and for `>` reads on from the caret with what was open there instead of copying the whole file twice and scanning both copies from the start; the copy with the new tag is still made when the file without it is not well formed, where its answer matters. A bookmark's line is found by counting line breaks a block at a time instead of listing every line start above it. The end two texts have in common, which recent places and bookmarks compute after every keystroke, is compared in blocks rather than a character at a time. Inline hints move in place instead of being copied into a new list of new records. The C# typing plan asks whether a statement is a case label without making a string of it. A documentation comment's fold title is built only for a group that folds.

Times, for scale only: in a Release build on this machine, median of 7 runs of the 200 keystrokes, the `>` plan went from 2.0 to 0.3 ms, the quote plan from 0.7 to 0.2 ms, the bookmarks' work from 1.4 to 0.4 ms, the change for recent places from 0.5 to 0.3 ms and moving 10,000 hints from about 0.2 to 0.03 ms per keystroke. The C# typing plan and folding took the same time as before. None of this was measured on Windows.

Measured and left as they are:

- **The editor hands the model a new copy of the whole text on every keystroke** (`EditorSurface.OnEditorTextChanged` sets `DocumentState.Content` from AvalonEdit's `Text`): 1,597,408 bytes for the C# file, on the large object heap, and one pass over the text. The document model, the language worker, Git, bookmarks, recent places, local history and the XAML services all take the text as a string, so ending this is a change to the document model, not a fix.
- **The language worker is sent the whole text**, not the change: 995,956 characters of JSON for the C# file. This happens after each pause in typing, and before a completion list, signature help or quick info, not on every keystroke; the latency benchmark above measured the synchronization at 1–20 ms. Sending changes needs versioned edits in the contracts, the worker and the client's replay of buffers after a restart, which is a redesign.
- **Scans to the caret.** A bracket, quote or Enter in C#, and a quote, `/`, `>` or Enter in XAML, still scan the file from its start to the caret (now without allocating). Making them incremental needs state kept across keystrokes.
- **Typing in a XAML file** gives every open XAML editor a new resource snapshot, so each starts its analysis again after its pause, and rebuilds the Problems list. That is in the shell and the project XAML analysis and changes what they report when, so it is left to a change of its own.
- **Git line changes** are computed on a background thread 250 ms after typing stops: 13 MB for a comparison of the C# file. Off the UI thread, after a pause.
- Constant per keystroke, not proportional to the file: the debounced analysis, Git, autosave, CodeLens and folding timers, the caret and selection handlers, semantic colours (already moved in place), and the margins, which draw only visible lines.

To run it again: `dotnet test tests/WpfStudio.Core.Tests --filter "FullyQualifiedName~WpfStudio.Core.Tests.Typing" --logger "console;verbosity=detailed"`; each measurement test writes its rows of the table.

| Check | Result |
| --- | --- |
| Application project and Core test project | 0 warnings, 0 errors |
| `WpfStudio.Core.Tests.Typing`, `TabsAndLocationsTests`, `BookmarkAnchorTests`, `EditorDecorationTests`, natively on Linux | 41 of 41 passed |

Not validated: the editor control on Windows (inline hints drawn from their new store, the typing plans inside the editor, bookmarks and recent places after real edits), any timing on Windows, and the parts of a keystroke that are WPF: rendering, the margins, folding's own update of AvalonEdit, bracket highlighting.

## Performance tracing (2026-11-11)

The IDE now measures itself: how long the UI thread keeps input waiting, every input event and dispatcher operation under the name of the code that ran, every language worker request from both sides, preview requests, Code Assist model runs, the parts of a keystroke and the wait for a completion list. Slow operations are written to `Logs/performance.log` as they happen, and **Help > Performance report** shows everything measured since the last report. See [performance tracing](docs/performance-tracing.md).

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine available. The solution was compiled there with .NET SDK 10.0.403 and `EnableWindowsTargeting`. WPF code ran on the .NET 10.0.14 Windows desktop runtime under Wine 9.0 with a virtual display, the test assemblies through xunit's runner API in place of `dotnet test`, each test class in a process of its own. Nothing here ran on Windows or with physical input, and the application itself was never started.

Every suite was run twice in the same environment, on the unchanged code and on this change, and compared test by test.

| Check | Result |
| --- | --- |
| Whole solution, every project and target framework including net48 | 0 warnings, 0 errors |
| Core suite, natively on Linux | 456 of 476 passed. The 20 others need Windows and are the same 20 that fail on the unchanged code, where 434 of 454 passed. The 22 new cases cover counting and percentiles, what is reported and when, a reset while other threads record, a call timed under its outcome, the names given to lambdas, local functions and resumed async methods, the report's layout, both probes, and the queued log file |
| Workspace suite, natively on Linux, with the Windows Desktop reference pack linked into the SDK and Windows targeting enabled for the fixture projects | 730 of 743 passed, against 728 of 741 on the unchanged code. The same 12 fail in both: ten start a worker from a `.cmd` file or read pipe identities through kernel32, one stands a Windows executable in for the CLI, and one ends a process tree |
| New Workspace cases, through a real worker process | 2: a load, an edit and a completion are timed on both sides, the worker reports its slow load to the client over the workspace connection and returns its own report, which starts its counting again; and an edit made during a load is measured as a wait that names the load |
| UI thread monitor on a real dispatcher, on Wine | 7 of 7: a posted callback and a resumed `await` are recorded under the methods that ran, an input event under its name with its handlers' time, a 600 ms block is reported as a stall that names what blocked, an operation running its own message loop is not counted as long, the log receives slow operations with a burst cut off and one notice, and a text change is timed in its parts |
| Shell suite on Wine | 775 passed and 66 failed, against 767 and 66 on the unchanged code. No case that passed before fails now, and the 8 more are the new cases. In both runs the same 66 cases fail, the same 11 classes end the process (the eight editor classes and three others that put a dialog or a drawn surface on screen), and the same one runs out of time. The earlier entries put the failures down to Git, `dotnet` and worker processes, which Wine does not have; that was not looked into again. This run was of a build one small change to the probe older than what is committed; the monitor, composition and designer classes were run again on the committed build, 101 of 101 |
| The private fields operation names are read from | `DispatcherOperation._method` and `_args` are present in WindowsBase 10.0.14 and 8.0.33, read from the runtime packs' metadata |
| The `WpfStudio` event source through dotnet-trace 10.0.750501, on Linux | With `--providers WpfStudio:0xFFFFFFFFFFFFFFFF:5` a three-second recording held 118 `Operation` and 59 `SlowOperation` events with their payloads. With `--providers WpfStudio` alone it held none, which is why the documentation gives the full form |
| Cost of recording, in a release build on four cores | 13 ns into a kept counter, 50 ns by name, 75 ns with the two clock reads, and no allocation |

Not validated, and to be checked on Windows before this is relied on: the application starting with the monitors attached, the menu command and its report in Output, the notice a long stall puts in Output, the names real sessions produce for layout, rendering and input, what the hooks cost the UI thread per operation, the editor surface's part of the keystroke timing and the completion list's timing (both compile, and every class that shows an editor ends the process on Wine), startup times, and the log across a real session.

Checking found three things. The method of the JSON-RPC library that the worker's timing was first written to override is private; the overridable one starts after a request has waited its turn, so the worker's figure excludes that wait and the documentation says where it shows instead. A lambda or local function that is itself async was named after its compiler-generated wrapper until a case for it was written. And a bare provider name records nothing with the current dotnet-trace, as above.

Review of the pull request found a fourth. A reset cleared a counter in place, field by field, so a measurement recorded at that moment could leave its count in the new period and its duration in the old one. A counter's period is now replaced whole. The case for it, three threads recording through 200 resets, failed on the first version with a count of 77 against a total of 75 ms, and passes now. The cost of recording was measured again afterwards, and the first figures, taken from a debug build of the library, were replaced.

## XAML colour swatches, colour picker and geometry preview (2026-12-17)

The XAML editor draws a swatch before each colour literal in a property that takes a brush or a colour, and before each `StaticResource` or `DynamicResource` reference the WPF index resolves to a `SolidColorBrush` or `Color` with a literal value (one level of indirection). Clicking a literal's swatch, or **Pick colour…** in the command palette, opens a colour picker that writes its change as one edit in the literal's own form; clicking a resource's swatch runs go to definition. Hovering path markup adds the shape WPF draws for it to the hover card. Swatches are computed off the UI thread from the model's text, for the visible lines and 80 lines either side, 250 ms after typing stops; an edit cancels the search and shifts the swatches already shown; files over 1 MB get none.

**This entry was not produced on Windows.** The change was written and checked in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the swatches, the picker, the hover preview or `Geometry.Parse`.

| Check | Result |
| --- | --- |
| `WpfStudio.Core.Tests`, `WpfStudio.App` and `WpfStudio.Shell.Tests` built one after another with `-m:2` | 0 warnings, 0 errors each |
| `XamlColourTests`, natively on Linux | 51 of 51 passed: every literal form and what must not parse, sc# in a German culture, the 141 named colours, the original's form and case kept when a colour changes (#RGB to #ARGB, #RRGGBB or #AARRGGBB only when needed, named to hex), HSV both ways for a grid of colours, colours found in brush and colour properties, setters, `GradientStop`, `<Color>` and property elements, and not in `Text="#1"`, `x:Uid`, `Tag`, `Margin`, comments, CDATA, bindings or `{}` escapes; only the requested range reported while a comment before it still counts; unfinished text; a 2 MB file returns nothing; path markup in `Data`, `Figures` and `StreamGeometry` and not in a resource reference or `Text`; resources through a real WPF index with Dark and Light definitions, the indirection, `Opacity`, the keys by colour and kind, and the project's colours most used first; DynamicResource preferred only where the file uses it more for that key |
| The suite with the 1 MB limit and comment skipping taken out, run before its last case was added | 2 of 50 failed (the 2 MB file, the range after a comment), as they should |
| `XamlColourEditorTests` in the shell suite | Compiles. Its 6 cases did not run: the suite needs the Windows desktop runtime, which the container does not have |

Checked by reading: every brush the swatches, picker and hover preview take by `SetResourceReference` exists in `StudioTheme.xaml` (`RaisedBrush`, `StrongBorderBrush`, `TextBrush`, `MutedBrush`, `SubtleBrush`, `DangerBrush`, `BorderBrush`); each binding path of the picker against `XamlColourPickerModel`, and that the two-way ones have public setters; that the `Eye` icon exists; that the only line added to `EditorSurface.cs` is the `Install` call after the inlay hint generator.

Not validated, and to be checked on Windows before this is relied on:

- How the swatches sit on the text line at different font sizes, and that clicking one does not move the caret or start a selection.
- The picker's layout, dragging in the square and bars, the number boxes, keyboard (Enter applies, Esc cancels) and closing by a click elsewhere; the "Use resource" choice with a real project.
- The hover preview's drawing in both themes, and `Geometry.Parse` on a background thread with its result frozen.
- Typing and scrolling cost in a large XAML file with many colours.

## XAML refactorings (2026-12-17)

Ctrl+. in a XAML file listed only the quick fixes, in the editor's context menu. It now opens the list C# uses, with refactorings after the fixes: extract to resource, extract to style, wrap in and remove wrapper, attribute and property element, StackPanel and Grid, self-closing and open tags, binding options, Add d:DataContext, and creating the property or command a binding names. The editor's Refactor menu lists them too. Refactorings that need choices open an overlay form, and every edit goes through the change review.

**This entry was not produced on Windows.** The change was written and checked in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the form, the overlay, the menu, the Ctrl+. list or the change review.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Workspace.Tests` and `WpfStudio.Shell.Tests` built one after another with `-m:2` | 0 warnings, 0 errors each |
| `XamlRefactoringTests`, natively on Linux | 48 of 48 passed. Each pins the text before and after: tabs and spaces, CRLF, comments between elements, attributes on several lines, one-line documents, a resource written after the content, App.xaml and merged dictionaries, entities and quotes in values, and the cases that must not be offered (the root, a brush, an undeclared prefix, markup that is not well formed, literals with no resource spelling). Four were added after review: binding options removed and added together, the `{}` escape of a literal, a style whose values use a nearer dictionary's resource, and a style that keeps the implicit style the element had. A second review added the cases that must not be offered because they would change shown text or lose markup: values whose spaces element text would trim or collapse, element text WPF had collapsed, comments beside what an action keeps, `xml:space="preserve"` around or inside the selection, a wrapper's `xml:lang`, and a relative path going to a dictionary in another folder |
| `XamlBindingMemberTests`, natively on Linux | 5 of 5 passed: a CommunityToolkit view model gets a partial `[ObservableProperty]` after its last one and a `[RelayCommand]` method, a hand-written one the same `OnPropertyChanged` setter, a plain class an auto-property, and nothing is offered for a middle step, a member that exists or an unknown DataContext; a comment that ends the last member's line stays on it |
| `XamlRefactoringFormTests` in the shell suite | Compiles. Its 4 cases did not run: the suite needs the Windows desktop runtime, which the container does not have |

Checked by reading: every `StaticResource` key the overlay and menu use (`OverlayCard`, `IconButton`, `AccentButton`, `SectionLabel`, `Caption`, `BooleanToVisibility`, `Presence`, `Not`), the `DynamicResource` brushes in both themes (`OverlayBrush`, `AccentBrush`, `DangerBrush`), the `Braces`, `Close` and `Check` icons, each binding path against the form view model, and that every two-way binding has a public setter.

Not validated, and to be checked on Windows before this is relied on:

- The overlay's layout, focus and keyboard (Enter applies, Esc cancels), and the Ctrl+. list in a XAML editor.
- The change review and undo for a refactoring that changes App.xaml or a merged dictionary that is not open, and for a created member in a view model that is not open.
- Going to a created member after the review is applied.
- Add d:DataContext from Ctrl+., which reuses the designer's edit and was not exercised from the editor.
- The XAML language suite as a whole: most of it reads the Windows SDK's WPF reference assemblies, so only the new classes ran.

Extract to UserControl was not built.

## View snapshots (2026-12-17)

The XAML Designer gained **Approve snapshot** and **Compare with snapshot**, and the WPF menu **Compare all view snapshots…**. A view is rendered in a preview process of its own, the same host and request the designer uses, and compared pixel by pixel with its approved PNG, with a per-channel tolerance and an allowance for one-pixel anti-aliasing shifts. The overlay lists each result and shows the approved and current pictures side by side or with the changed pixels highlighted. The comparison, the PNG reader and writer, the index and the store are in `WpfStudio.Core.Imaging.SnapshotCompare`.

**This entry was not produced on Windows.** The change was written and checked in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the designer buttons, the overlay, the menu item or a preview host render.

| Check | Result |
| --- | --- |
| `WpfStudio.Core`, `WpfStudio.Core.Tests`, `WpfStudio.App`, `WpfStudio.Shell.Tests` and `WpfStudio.Preview.Tests` built one after another with `-m:2` | 0 warnings, 0 errors each |
| `ViewSnapshotCompareTests` and `ViewSnapshotIndexTests`, natively on Linux | 38 of 38 passed: identical pictures, differences inside the tolerance, a one-pixel edge shift absorbed and a new colour beside an edge not, a changed rectangle found with its region and mask, near regions merged and far ones kept apart, a size change, the changed-pixel allowance, PNG round trips and PNGs written with each filter and colour type, a damaged PNG and a damaged index refused with a message, the index written the same way twice, unsafe file names in an index refused, scenario names that are not valid file names or differ only in case, the three places snapshots can be kept, an approval writing the picture and the index, twelve overlapping approvals all kept, and the Git commit read from a repository and from a worktree |
| `ViewSnapshotService` against a fake renderer, natively on Linux | 6 of 6 passed. The service and its host interface do not use WPF, so they were compiled into a scratch net10.0 test project that links the two files: approve then compare unchanged twice without the index changing, a changed colour found as the region (20, 10, 10 × 10) and approved, Compare all reporting unchanged, changed (from the text of an open editor), missing (view deleted) and new (a scenario declared after approval) with the approved width, two renderers for two workers, cancellation, a damaged index reported and left as it was, and a failed render and a view factory in Source mode never approvable |
| `ViewSnapshotTests` in the shell suite | 14 cases. The 12 that use only the overlay's view model ran natively on Linux, 12 of 12 passed, in the same scratch project: the view model and its result row were linked as they are, with stand-ins for the two WPF types they name (`BitmapSource`, and the viewer's pictures, which are not drawn there). They cover Compare all listing its results and ending, a second run after the first and after a cancelled one, approvals after a run, declining to replace, the data folder and a damaged index. The first version of Compare all took its run number before clearing the list, which moved the number on, so every result and the end of the run were dropped and the run never ended; 4 of these cases fail on that version and pass now. The other 2 cases need the whole shell and only compiled: the message without a solution and the designer's native preview kept hidden while the overlay is open |
| `ViewSnapshotPreviewTests` in the preview suite | Compiles. Its 2 cases did not run: they start the real preview host. One renders a view with text, a gradient border and a square twice in the same process and expects the default comparison to call it unchanged; the other changes the square's colour and expects one region around it. Neither asserts exact pixels, and the host is given three minutes per request |
| Comparing two 1920 × 1080 pictures, release build, four cores of an Intel Xeon at 2.1 GHz with a load average of about 6 | Unchanged: 0.9 to 1.2 ms. A 400 × 120 rectangle changed: 2.6 to 3.5 ms. Every pixel changed: 66 to 70 ms, 11 to 19 ms without the anti-aliasing allowance. Decoding both PNGs and comparing them, as Compare all does per view: 26 to 28 ms. The first call of a process adds 3 to 11 ms |

Checked by reading: every `StaticResource` key the overlay and the designer buttons use (`OverlayCard`, `IconButton`, `QuietButton`, `AccentButton`, `Caption`, `SectionLabel`, `ActivityBar`, `BooleanToVisibility`, `Presence`), the brushes in both themes, the `Close`, `Stop`, `Refresh`, `Image`, `Markup`, `Check`, `FolderOpen` and `Diff` icons, and each binding path against its view model.

Not validated, and to be checked on Windows before this is relied on:

- The two preview host cases above, and that two renders of a real project's view compare as unchanged with the default tolerances under software and hardware rendering.
- The overlay's layout, keyboard (Esc closes, Ctrl+Enter approves, F5 compares all), the busy indicator, the pictures in both tabs and the location dropdown.
- The designer buttons at the end of the zoom controls, the confirmation before replacing a snapshot, and that the designer's native preview stays behind the overlay.
- Compare all on a real solution: two preview processes at once, Compiled mode and scenarios with a built assembly, and how long it takes.
- Approving into a folder another program is watching or has locked.

## Design-time data in the designer (2026-11-10)

The designer reported `d:DataContext="{d:DesignInstance …}"`, `d:DesignData`, `CreateList` and every markup extension in a `d:` attribute as unsupported and dropped them, so a view that depends on its view model previewed empty. The preview host now resolves those declarations, generates sample values for a declared type without running its constructor, pairs a view that declares no DataContext with the view model named for it, and repeats a render without design-time values when one fails on them. The designer names the data in use and can write a matched view model into the view; the language service types a `d:DataContext` declared with `x:Static`, `StaticResource` or `Binding`. See [design-time data](docs/xaml-preview-scenarios.md#design-time-data).

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine available. The solution was compiled there with .NET SDK 10.0.403 and `EnableWindowsTargeting`. WPF code ran on the .NET 10.0.14 Windows desktop runtime under Wine 9.0 with a virtual display, the test assemblies through xunit's runner API in place of `dotnet test`. Nothing here ran on Windows, on .NET Framework, or with physical input, and the rendering is Wine's, with substitute fonts.

| Check | Result |
| --- | --- |
| Whole solution, every project and target framework including net48 | 0 warnings, 0 errors |
| Preview suite on Wine, with real preview host processes | 294 of 325 passed. The 31 others cannot run there: 14 need .NET Framework and 17 need native window sessions Wine does not provide. Before any change, the 148 cases that need no separate host process passed in the same environment, and each of them still does |
| New preview cases | 48: generated values for a view model whose constructors throw, computed members, collections, records, immutable and read-only collections, collection views, self-referencing types, collection types that hold themselves, interface types, `IsDesignTimeCreatable` with a failing constructor, `CreateList`, `d:DesignData` files and their path limits, `d:SampleData`, ordinary markup in `d:` attributes, template shapes, `d:DesignSource`, `d:IsHidden`, the repeated render, name matching and its off switches, and one case through a real host process |
| Shell cases on Wine | All 159 cases of the 17 test classes that use the designer, its source host or the change review passed. The whole shell suite was not completed there: its Git, build and worker-process cases need tools Wine does not have |
| Core suite on Wine | 429 of 437 passed, including the 8 new cases for the declaration edit. The 8 others are scaffolding cases that evaluate or build a project with `dotnet` |
| Workspace XAML language cases, natively on Linux | 311 of 589 passed. The 278 others read the WPF reference assemblies of a Windows SDK installation (`packs/Microsoft.WindowsDesktop.App.Ref`), which a Linux SDK does not have; the same 278 failed on the unchanged code, where the 14 new design-context cases did not exist |
| The designer pane and its view model on the real preview client and host process, against a sample project whose view declares no DataContext and whose view model takes a service | Matched `OrdersViewModel` by name, drew five orders with a computed total and a selected first row, labelled the toolbar `OrdersViewModel · sample data, matched by name`, and **Declare** proposed ` xmlns:vm="clr-namespace:Shop.ViewModels" d:DataContext="{d:DesignInstance Type=vm:OrdersViewModel}"` |

Not validated, and to be checked on Windows before this is relied on: the .NET Framework host running the new code (it compiles for net48 and uses only `FormatterServices`, reflection and `DynamicObject` there, but no case executed it), the loaded-application UI suite, Interact mode against generated sample data, publishing, and real solutions. `Directory.Build.props` now recognizes a fixture folder by either path separator, which is what lets the solution compile on Linux at all; on Windows the condition reads as before.

The tests found one fault in the first version: `d:DesignSource` on a `CollectionViewSource` was refused, because the host's quick type lookup does not know `System.Windows.Data`. Review found another before any test did: a design data declaration was recorded as applied before a conflicting second declaration for the same property could cancel it. Review of the pull request found a third: a collection type that holds itself, such as `class Nodes : List<Nodes>` or Json.NET's `JToken`, nested without end in the sample generator, because only a model counted as a level and against the object budget. Its test did not finish on the first version and passes in 0.2 s now.

## Project dependencies (2026-12-17)

**Tools > Project dependencies…** opens an overlay with each project's references, what they bring in, "why is this here" for any package, an "appears unused" or "cannot tell" verdict per direct reference, and **Remove reference…** through the change review. Reading the restore file is in `WpfStudio.Core.Projects.Dependencies`; which references the compiled code uses comes from the language worker (`GetProjectDependencyUseAsync`, which calls Roslyn's `GetUsedAssemblyReferences` only when the compilation has no errors).

**This entry was not produced on the Windows workstation the rest of this record describes.** It was written in a Linux container with .NET SDK 10.0.405, compiling with `EnableWindowsTargeting`. No WPF code ran: the overlay's XAML was checked by reading only.

- **Core, run natively:** 40 tests in `ProjectDependenciesAssetsTests`, `ProjectDependenciesUseTests` and `ProjectDependenciesRemovalTests` passed: restore files in format 4 (graphs named by alias) and format 3 as Visual Studio writes it on Windows (graphs named by framework, backslashes and a drive letter, two frameworks, paths compared without regard to case); a file over 1 MB with a 200 KB string read through the bounded stream; a byte order mark; broken, missing and stale files; cancellation; "why" paths shortest first, and bounded on a dense graph; the verdicts (used through a package only it brings in, shared packages, analyzers, build files, content, native and run-time-only files, a compile error, a XAML mention, several frameworks merged); and removing a package reference with LF and CRLF line ends.
- **Worker, run natively:** `ProjectDependenciesWorkerTests` restores one small net10.0 project from the local package cache with CommunityToolkit.Mvvm 8.4.2 (used), Newtonsoft.Json 13.0.4 (unused) and WpfAnalyzers 4.1.1 (analyzers only), loads it in the real worker and checks used, appears unused and cannot tell; after an edit that breaks the build every reference says cannot tell. The filter `ProjectDependenc` ran 15 tests, this one and the 14 existing `ProjectDependencyTests`, all passed.
- **Shell tests, compile only here:** `ProjectDependenciesShellTests` (3 cases). The view model and its tree rows do not use WPF, so they were also compiled into a scratch net10.0 test project with the two view-model cases: both passed (the tree's verdicts, the filter, the "why" list, a declined removal, and a failed check leaving every reference at cannot tell). The palette case did not run.
- Built with 0 warnings and 0 errors: `WpfStudio.Core`, `WpfStudio.Workspace`, `WpfStudio.App`, `WpfStudio.Core.Tests`, `WpfStudio.Workspace.Tests`, `WpfStudio.Shell.Tests`.
- Checked by reading: every `StaticResource` and `DynamicResource` the overlay uses exists (`OverlayCard`, `Card`, `Badge`, `Caption`, `SectionLabel`, `IconButton`, `BooleanToVisibility`, `Presence`, `WarningSoftBrush` and the other brushes), every glyph name exists, and the only two-way bindings are to settable properties.

Not validated, and to be checked on Windows: the overlay drawn and used in the real window (the tree, badges, splitter, progress bar and Esc); the change review over it and the restore after a removal; the designer's native preview staying hidden while it is open; a solution with many projects or a very large restore file; a WPF project whose only use of a package is in XAML, end to end; .NET Framework projects with `packages.config`, which show their own references only.

## Private and local package sources (2026-12-17)

Browse in **Tools > NuGet packages** searches any configured source and **All sources** at once, offers **Sign in…** and **Try again** for a feed that needs signing in, notes the source mapping for the selected package, and a new **Sources** tab lists, adds, enables, disables and removes sources. Reading `dotnet package search` and `dotnet nuget list source` output, the address and name checks, the command lines, the merge and the `nuget.config` chain with `packageSourceMapping` are in `WpfStudio.Core.Packages` (`PackageFeed*`).

**This entry was not produced on the Windows workstation the rest of this record describes.** It was written in a Linux container with .NET SDK 10.0.405, compiling with `EnableWindowsTargeting`. No WPF code ran: the XAML was checked by reading only.

- **Real command output as test data.** With SDK 10.0.405, `dotnet package search --format json` was run against a folder feed (a hit, no hit, `--exact-match`), a missing folder, an `http://` source without `allowInsecureConnections`, unreachable and refusing local hosts, and nuget.org with its search host blocked; `dotnet nuget list source` in both formats and with no sources; `dotnet nuget add source` with a missing `--configfile`, and with a password (which on Linux fails because the SDK cannot encrypt it there). The outputs are kept in the tests with folder paths shortened. An unreachable feed, a 401 and a 403 all print the same "Unable to load the service index" line, so a feed that needs signing in is recognised from the HTTP answer to the service index, not from the SDK's text.
- **Core, run natively:** the filter `PackageFeed` ran 122 tests in `PackageFeedSearchTests` and `PackageFeedSourceTests`, all passed: the search and list readers on the captured output, problems told apart (sign-in, unreachable, insecure http, missing folder, unknown source, old SDK), the merge (one row per package at its highest version, the first casing kept, sources in order), name and address checks, the command lines (a password shown as `***`, scrubbed from output), the config chain (closest file wins, `<clear/>`, `<remove>`, lowercase file names) and the mapping (exact pattern over longest prefix over `*`). One of them builds two packages with `ZipFile` into a folder and runs the real `dotnet package search` on it with its own `nuget.config`, so no network is used. The merge test failed on the first version (it kept the casing of the highest version's id) and passed after the fix.
- **Shell tests, compile only here:** `PackageFeedTests` (37 cases) against a fake service and against the real `NuGetPackageService` with a fake `dotnet` and HTTP stub. The pane's view models and service do not use WPF, so they were also compiled into a scratch net10.0 test project that links the files of `Features/Packages` with these tests and the existing `PackageSolutionTests` and `PackageManagementTests`: all 84 cases passed. With the `***` masking removed from the displayed command, the two password tests (the service's report and every string the pane holds after an add) failed, and passed again with it.
- Built with 0 warnings and 0 errors: `WpfStudio.Core`, `WpfStudio.Core.Tests`, `WpfStudio.App`, `WpfStudio.Shell.Tests`.
- Checked by reading: every `StaticResource` and `DynamicResource` the new XAML uses exists, every binding path is a public member of its data context, and the only two-way bindings are to settable properties; the password box is read in code-behind and cleared when the tab unloads.

Not validated, and to be checked on Windows: the Sources tab and the sign-in banner drawn and used in the real window; **Sign in…** running in the Terminal pane with a real credential provider (Azure Artifacts, GitHub Packages); a real authenticated feed answering 401; adding a source with a password, which only Windows can encrypt; a feed on a network share; SDKs older than 8.0.200 (the message is tested with their reported error text, not run); machine-wide NuGet configuration files, which are not read.

## Packages for the whole solution (2026-12-17)

**Tools > NuGet packages** gained a scope dropdown that starts with the entire solution, and Updates, Vulnerabilities and Consolidate tabs; Installed can show transitive packages and deprecation marks. The readers, the version order, the text edits, the central-management detection and the why-graph are in `WpfStudio.Core.Packages`.

**This entry was not produced on the Windows workstation the rest of this record describes.** It was written in a Linux container with .NET SDK 10.0.405, compiling with `EnableWindowsTargeting`. No WPF code ran: the pane's XAML was checked by reading only.

- **Real command output as test data.** Two throwaway solutions were restored from nuget.org with SDK 10.0.405: one with a project targeting net8.0 and net10.0 that references Newtonsoft.Json 12.0.1 (GHSA-5crp-9r3c-p9vr), System.Net.Http 4.3.0 (GHSA-7jgj-8wvc-jh57) and the deprecated WindowsAzure.Storage 9.3.3, a project with Newtonsoft.Json 13.0.1 and Humanizer.Core 2.14.1, and a project whose only reference, WindowsAzure.Storage, brings in Newtonsoft.Json 10.0.2; the other under central package management with a `VersionOverride`. The output of `dotnet list package` with `--outdated` (also `--highest-minor`, and `--highest-patch --include-prerelease`), `--vulnerable --include-transitive`, `--deprecated`, `--include-transitive`, the plain list, the "no vulnerable packages" and "no deprecated packages" shapes, and the failure of an unrestored project with `--no-restore`, plus two `project.assets.json` files, are pinned in `tests/WpfStudio.Core.Tests/Packages/Data` with the folder paths replaced.
- `dotnet nuget why` prints nothing when its output is redirected (SDK 10.0.405 writes its tree only to a terminal), so "brought in by" is read from `project.assets.json` instead, for every SDK.
- **Core, run natively:** 68 tests in `WpfStudio.Core.Tests.Packages` passed: the readers on the pinned output (multi-framework merge, the offer per project under `--highest-minor`, empty and error shapes, a notice line before the JSON, an SDK without `--format`), version order with prereleases and four-part versions, edits to `.csproj` and `Directory.Packages.props` byte-identical outside the version (CRLF, comments, odd spacing, single quotes, Version elements), property-valued, conditioned (on the item, its group or a Version element) and range versions refused with the property or condition named, central-management detection through the project, `Directory.Packages.props` and `Directory.Build.props` (a props file further up counts only while the nearer one imports it), each file read once so the write's check sees any outside change, consolidation, conversion to central management and its refusals (including a project that turns it off itself, sits under a nearer props file or outside the new file's folder, a version on an `Update` item or in a `Directory.Build.props`; lowercase `version` metadata is moved), the why-graph on both assets files, writing with the byte order mark kept, a read-only file stopping the write before anything is written, a write that fails part-way putting back the files already written, and undo, and the settings file.
- **Shell tests, compile only here:** `PackageSolutionTests` (12 cases) against the real `NuGetPackageService` with a fake `dotnet`. The pane's view model and service do not use WPF, so to run them on Linux they were also compiled into a scratch net10.0 test project that links the files of `Features/Packages` with these tests and the existing `PackageManagementTests`: all 12 new and all 34 existing cases passed, the existing ones including the real CLI install, update and removal from a local feed.
- Built with 0 warnings and 0 errors: `WpfStudio.App`, `WpfStudio.Core`, `WpfStudio.Core.Tests`, `WpfStudio.Shell.Tests`.
- Checked by reading: every `StaticResource` and `DynamicResource` the new XAML uses exists (`Badge`, `Caption`, `SectionLabel`, the implicit `ListBox` style, `BooleanToVisibility`, `DangerSoftBrush`, `WarningSoftBrush` and the other brushes in both palettes), every binding path is a public member of its data context, and the only two-way bindings are to settable properties.

Not validated, and to be checked on Windows: the pane drawn and used in the real window (the new tabs, the badge on Vulnerabilities, the version dropdowns that load when opened, advisory links); the change review showing a package edit and the shell's reload after it; the check after a solution opens in the real application, and that it does not slow the load; SDKs older than 7.0.200 (the message is tested with their reported error text, not run); authenticated or offline feeds; a solution with a `.slnf` filter; very large solutions, whose lists stop at 500 rows.

## Language worker performance on a large solution (2026-12-17)

Four changes to the language worker, each measured on its own and then together. Measured in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`) with 4 processors shared with other builds, not on the Windows workstation above. Timings are from the worker in process, without the window or the named pipe.

**Method.** `tests/WpfStudio.PerfPass` (not in `WpfStudio.sln`, so CI neither builds nor runs it) generates a synthetic solution of 40 projects: a shared library with an 8,000-line file, 14 chained class libraries of 100 services each, 24 WPF libraries of 25 views each with a 1,145-line view, and a WPF app: 3,946 C# files and 627 XAML files. It drives a `WorkspaceEngine` the way the editor does and records, for each request, the time and the bytes allocated (`GC.GetTotalAllocatedBytes`), with server GC as the worker uses. The first sample of each request is reported apart; the figures below are medians of the later 3 to 6. The unchanged code and the changed code ran in turn, A B B A, in separate processes on the same generated solution, and both medians are given. Every answer was compared by a digest of its locations, warnings or edits: all 27 requests answered the same in both builds. No test asserts a duration.

| Request | Before (A runs) | After (B runs) |
| --- | --- | --- |
| Find References, `EntityBase.Name` (8,802 locations) | 805 / 838 ms, 683 MB | 369 / 329 ms, 142 MB |
| Rename preview, `EntityBase.Name` (refused: more than 512 XAML files) | 763 / 796 ms, 635 MB | 104 / 119 ms, 93 MB |
| Rename preview, a local variable | 5,341 / 5,998 ms, 1,204 MB | 355 / 560 ms, 131 MB |
| Rename preview, a private field whose name ten other projects use | 5,454 / 5,820 ms, 1,204 MB | 2,813 / 2,140 ms, 494 MB |
| Verify every closed C# file against the disk (part of each of the above) | 140 / 145 ms, 336 MB | 104 / 70 ms, 83 MB |
| Check every project's XAML, again after a change | 3,570 / 4,557 ms, 1,426 MB | 146 / 153 ms, 88 MB |
| Check every project's XAML after one file changed | 212 / 309 ms, 111 MB | 151 / 153 ms, 88 MB |

What each change does:

- **XAML analyses kept for a scan** (`WorkspaceEngine.State.cs`). The per-file cache of the whole-solution XAML check held 512 entries and dropped the oldest first. With 512 files or more, every scan dropped the entries it was about to use, and one changed project made the next scan analyze every file again. It now drops the least recently used entry; `PerfPassXamlBatchCacheTests` shows a scan after one project changed analyzing that project's 26 files, not 512.
- **Model sources read whole** (`WorkspaceEngine.XamlProject.cs`). Every Find References, rename and CodeLens count first compares each closed C# file with the disk. A file that fits the budget is now read in one call and decoded at once, as `StreamReader` would have decoded it. `PerfPassDiskTextTests` compares the result with the old reader on 61 files: byte order marks, invalid and cut UTF-8, odd-length UTF-16, Latin-1, budget edges and 40 random files.
- **Binding references kept per compilation** (`WorkspaceEngine.XamlSymbolOccurrences.cs`). The same requests walk the binding paths of every XAML file, about 280 ms of each. What a file's bindings refer to depends on its text, its compilation and the resources its project reaches, so the answer is kept until one of them differs. `PerfPassXamlOccurrenceCacheTests` changes each of them in turn and checks the references after each.
- **Rename compiles what it can change** (`WorkspaceEngine.RenameChecks.cs`). A rename was compiled with every project that depends on the one it edits, twice. Projects are now left out when the rename edits nothing another project can see, by the rule the closed-file error check uses, and none of their files has the old or new name, which a use of an inaccessible member would have, or a Unicode escape (`\u005fcount` spells `_count`). `PerfPassRenameCheckTests` covers private, internal, public, partial, attributed and struct members, local variables, and a rename that is still refused because another project names the private field, plainly, through an escape or with `@`.

Unchanged and already fast on the same solution: a keystroke 0.5 ms, completion after a dot 23–32 ms, signature help 5–8 ms, Quick Info 11 ms, diagnostics after an edit 41–51 ms, XAML completion, hover and definitions 1 ms. In Core on the 8,000-line file: text search about 1 ms, a diff 2–5 ms, folding 2.4 ms, line anchors 0.4 ms, completion matching 0.2 ms, a local history entry 8.5 ms.

Found and not changed, because the files are part of other open work: a keystroke in the 8,000-line file takes 86–100 ms and 24 MB, half of it comparing the whole text and counting every identifier twice in `WorkspaceEngine.UpdateDocumentAsync`; the first CodeLens count of that file takes 8–10 s. Semantic colours of that file take about 0.9 s, inside Roslyn. Loading the solution takes 30–37 s, of which MSBuild takes 23 s. Diagnostics of the 1,145-line view take 74–79 ms and 74 MB, spread over five analyzers that each read the file again.

- Workspace tests of this change: `PerfPassXamlBatchCacheTests`, `PerfPassDiskTextTests`, `PerfPassXamlOccurrenceCacheTests` and `PerfPassRenameCheckTests` pass, and each failed with its change taken out or altered. `XamlSymbolIntegrationTests`, `XamlResourceBindingIntegrationTests`, `XamlNameRefactoringIntegrationTests`, `XamlNameProjectionIntegrationTests`, `XamlLiveFieldIntegrationTests`, `XamlResourceScaleIntegrationTests`, `CodeLensIntegrationTests`, `CodeLensBudgetTests`, `DeclarationVisibilityTests` and `WorkspaceIntegrationTests` pass, except `CancellingBuildTerminatesItsRunningProcessTree`, which starts `powershell`.

Not validated: any of it on Windows, through the named pipe or in the window; solutions other than the synthetic one; the first request of each kind, which is dominated by compiling and varies by seconds between runs here.

## .NET Framework preview host (2026-11-05)

Previewing a net48 project using DevExpress failed with `Method not found: 'System.String System.AppDomainSetup.get_AppDomainManagerType()'`. The .NET 10 host loaded the Framework build of `DevExpress.Xpf.Core`, whose `ApplicationThemeHelper.GetIsWebApp` reads that .NET Framework-only property during theme setup. A real net48 `SimpleButton` reproduced the exact message through the real client and host before any change.

| Check | Result |
| --- | --- |
| Clean checkout of `main` plus this change, restored and built from nothing | 0 warnings, 0 errors |
| Preview suite, including 16 cases with real net48 fixtures | 277 passed |
| Loaded app UI | Passed on the clean checkout |
| Inspection | 222 passed |
| Core, Workspace, Runtime, Database, Shell, NativeView, Profiling, Code Assist | Only the failures below |
| `tools/Publish.ps1` on the clean checkout | Succeeded. The package adds 43 files and 7.1 MB in `PreviewHost.Framework`, with license notices |
| Packaged 64-bit and 32-bit hosts | Each passed a native attach, focus and detach case |
| Preview suite with `WPFSTUDIO_PREVIEW_HOST_UNDER_TEST` on this host | 184 of 272 passed. The failures load .NET fixtures, which cannot run on .NET Framework |

Failures in the full run, none in code this change touches: `ConflictsParseWithAndWithoutBaseAndResolve`, `CSharpFoldsBlocksRegionsUsingsAndComments` and `AutomaticReloadAppliesOnlyToFilesWithoutUnsavedEdits` (known, fixed by PR #37), `WatchedModelChangeRestoresHealthyEditor…` (known to be intermittent), and `TerminalDisposalTests.BackgroundDisposalClearsBoundSessions…` once, which then passed 6 of 6 alone. `LiveEditingLifetimeTests.OperationLimitKeepsOriginalOutcomes…` failed once on this change and once on an untouched `main`, so it is intermittent on both.

Real solutions, read without building or editing them:

| Project | Result |
| --- | --- |
| A legacy net48 application using DevExpress 24.1, Source and Compiled, through the real client | Rendered 386 and 358 visual nodes in 14 s and 11 s on first render, with its `LayoutControl` and `GridControl` |
| A legacy WinExe with default Prefer32Bit, through the loaded shell | Found the build in `bin\Debug` where evaluation said `bin\x86\Debug`, and chose the 32-bit host. It then correctly reported a missing 24.1 theme assembly: only 24.2 is installed on this machine, so the application cannot run here either |

The tests found two faults an ordinary port would have shipped. The engine bound to the transport's `System.Memory` through `array.Contains` as soon as that package was referenced, and a project's older `Newtonsoft.Json` blocked the engine's own copy until the lookup was registered in the domain manager. Rebuilding and publishing found two more in the project files: naming the framework on a project reference built the host twice into one `obj` folder, and restoring the application with `-r win-x64` removed the 32-bit host's inferred runtime target.

Not exercised: clicking through a Framework preview by hand in the running application (native interaction is covered by process tests only), and data-bound DevExpress grids through a scenario factory.

## Blame on every line and a commit graph (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405 and git 2.43.0, building with `-p:EnableWindowsTargeting=true`. WPF cannot run there, so no editor, note, margin, card or graph was drawn, pointed at or clicked.

| Check | Result |
| --- | --- |
| `src/WpfStudio.App` build | 0 warnings, 0 errors |
| `tests/WpfStudio.Core.Tests` build | 0 warnings, 0 errors |
| `tests/WpfStudio.Shell.Tests` build | 0 warnings, 0 errors (compiled only; this project cannot run on Linux) |
| `GitBlameLineTextTests` in Core (note text and relative age with a fixed clock, the margin's fixed-width text in a given time zone, runs, age shades, the size limits, the toggles' file) | 8 passed |
| `GitGraphLanesTests` in Core (linear history, a merge, an octopus merge, two roots, a branch whose newer commits are not listed, more than twelve lanes, a page appended keeping rows and colours, a changed history, parents read from the history record) | 9 passed |
| `GitFeatureTests` in Core, which read the history record that now keeps the parents' IDs | 37 passed |

Two of the graph tests were seen to fail with the lane state's colour counter left out of a page's continuation and with merging lanes left open.

Compiled only, to run on Windows: `GitBlameLineTests` in Shell (4 cases against real repositories whose commits the test dates): the note for committed and unsaved lines of a `.txt` file with a fixed "now", the runs and shades of that blame, "Not committed yet" from the change margin while blame is behind the text, the toggles reaching open editors, the palette and their file, and the graph of a merge, hidden for a file's history.

Checked by reading: the two View menu items bind `BlameLines.ShowEveryLine` and `BlameLines.ShowCurrentLine`, settable properties of the shell's `BlameLines`; the history row template's `GitGraphCell` binds `Tag.Graph` on its `ListBoxItem`, whose `Tag` the `CommitItem` style sets to the History view model; the brushes the drawing code looks up (`InlayHintBrush`, `MutedBrush`, `AccentBrush`, `SubtleBrush`, `SurfaceBrush`) exist in both themes; the history card is the existing `BlameHistoryCard` template.

Not validated, and to be checked on Windows: the note's place after the line's end (with word wrap, folding, lens rows above the line, and a line wider than the view), that hovering or clicking it opens the card and that Quick Info does not open over it, the card closing as the pointer leaves; the margin's width, text and shading in both themes and at other zoom levels, its card on hover and the commit opening in History on a click; that the View menu's toggles bind when the window loads, so a saved "every line" applies to files opened before the menu is used; the graph's lines meeting between rows at the list's padding (the `Overhang` of 9), with refs that wrap a row to two lines, and when a row is selected; the time Git takes to blame very large files.

## Git daily work: discard, partial staging, amend, stash, branches and history actions (2026-12-17)

Checked in a Linux container with .NET SDK 10.0.405 and git 2.43.0, building with `-p:EnableWindowsTargeting=true`. WPF cannot run there, so no window, pane, dialog or diff selection was shown or clicked.

| Check | Result |
| --- | --- |
| `src/WpfStudio.App` build | 0 warnings, 0 errors |
| `tests/WpfStudio.Core.Tests` build | 0 warnings, 0 errors |
| `tests/WpfStudio.Shell.Tests` build | 0 warnings, 0 errors (compiled only; this project cannot run on Linux) |
| `GitParityTests` in Core (patch building, discard plans, ref names, stash and ref parsing, workflow commands, each against real repositories) | 47 passed |
| `GitDailyWorkTests` in Shell (12 service, 12 view-model and 20 safety cases against real repositories) | 44 passed, together with copies of three `GitIntegrationTests` (notification and untracked-file tests), in a scratch net10.0 project that compiles the App's Git sources and these test files unchanged, since the Shell project itself cannot run here |

The tests found one fault: deleting a branch never listed the commits only that branch had, because `--exclude` before `--branches` takes a name relative to `refs/heads/`. They also showed that the new refusal type for local changes would have broken two existing tests that expect exactly `InvalidOperationException` saying "Commit or stash"; the refusal stays that type and wording, marked so Stash and retry can recognise it.

After review, a failing test came first for each of these faults, and every one of those tests now passes (`GitDailyWorkTests.Safety.cs`):
- A hard reset read the files it names before saving open documents. Discard did the same for the size of the change it describes.
- Git writes over ignored files without asking. Hard reset, switch, merge, cherry-pick, revert, checking out a remote branch, creating a branch and switching to it, and pull in every mode wrote over an ignored file, or an untracked one, that the incoming commit tracks. Each now refuses and names the files.
- Fix up rewrote across merge commits and dropped what only the merge changed. It now refuses when a merge comes after the target, or when any rewritten commit is on a remote.
- Discard all, or discarding a staged deletion, wrote over a file re-created at that path.
- A failed Stash and retry did not say where the changes were.
- A discard that stopped part way did not name what was already in the Recycle Bin.
- Line operations acted on lines that saving open documents had changed since the diff was shown.
- A line discard in a file with mixed line endings, under `core.autocrlf`, rewrote the endings of the whole file.
- A branch delete said nothing is lost when only a stale remote-tracking branch held its commits.

The pane now refreshes after a failed action too; editors reload then only when the action had already changed files (a stash, or files moved to the Recycle Bin). Outside hard reset, WpfStudio checks only for ignored files, since Git itself refuses, with its own message, to write over untracked ones. Stash with untracked files was tested and keeps ignored files, and applying a stash never writes over an untracked file.

Checked by reading only: every new binding path, command, resource key, converter and glyph in `GitPane.xaml` and the new `GitStashesView`, `GitBranchesView`, `GitCompareView`, `GitCommitOptions`, `GitLineActions` and `GitRefForm` controls; the diff view's line selection (`DiffView.Selection.cs`); the Recycle Bin call (`GitRecycleBin.cs`, Windows only).

Not validated: anything on screen or by keyboard, selecting lines in split and inline diffs, multi-select in the change lists, the Recycle Bin itself, Windows paths and line endings in the new tests, and pull, fetch and prune against a real hosted remote with credentials (the tests use local bare repositories).

## Several carets and selections (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405, building with `-p:EnableWindowsTargeting=true`. WPF cannot run there, so no editor was shown, typed into or clicked, and no caret was seen on screen.

| Check | Result |
| --- | --- |
| `src/WpfStudio.App` build | 0 warnings, 0 errors |
| `tests/WpfStudio.Core.Tests` build | 0 warnings, 0 errors |
| `tests/WpfStudio.Shell.Tests` build | 0 warnings, 0 errors (compiled only; this project cannot run on Linux) |
| `MultiCaretTests` in Core (merging, toggling, removing the last caret, the 10,000 cap, typing, Enter, Tab, Backspace, Delete, word deletes, paste split, copy and cut, moves by character, word, line, Home and End, adding above and below, next and every occurrence, line reading; with tabs, CRLF, carets at offset 0 and at the end, adjacent carets, touching selections, a caret inside a selection and surrogate pairs) | 68 passed |

With the merge of a caret at a selection's edge and the `\r\n` step taken out of the logic, `MultiCaretTests` failed (2 cases), and passed again with them back.

Compiled only, first run on Windows CI: `MultiCaretEditorTests` in Shell (10 tests through a real `EditorSurface`, shown off screen so keys and commands take their real route): typing at three carets and one undo, editing and caret commands at every caret, next occurrence twice then typing, every occurrence through the view model's request, paste split by lines with copy and cut, carets above and below, Esc through a real key event in a shown window, completion and bracket pairing kept out with two carets and back with one, and a format edit or a reload returning to one caret.

Checked by reading only: the order of the editor's handlers (the layer's key handler runs before the editor's own Esc, Tab and Ctrl+Space handling; text input and commands are taken in their tunnelling preview at the editor, before completion, typing assistance and AvalonEdit's own commands); the Edit menu's Carets submenu bindings against the new `ShellViewModel` commands; drawing the other carets and selections in the visible lines only.

Not validated: anything on screen or by keyboard on Windows, including whether Ctrl+Alt+Up and Ctrl+Alt+Down reach the editor on machines whose graphics driver takes them to rotate the screen, Shift+Alt+; on keyboard layouts where `;` is on another key, Ctrl+Alt+Click with an AltGr layout, the look of the other carets beside the blinking primary one, and typing speed with thousands of carets.

## Code Assist line model 4.0.0 (2026-11-05)

Line model 4.0.0 read exactly what 3.0.0 read, by dataset hash. It is a 6-layer transformer with a copy head instead of a GRU, and a learned gate scores each finished line. The aim was more whole lines and fewer lone words and accessors.

All rows are the same 6,000 stops per code base, on code the model never trained on:

| Code | Version | Offers | Right when it offers | Wrong per 100 | Whole lines | Not accessors or punctuation | 15+ characters | Characters saved | Offers that are whole lines | Offers that are accessors |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 8 private repositories | 4.0.0 | 10.0% | 71.7% | 2.8 | 4.4% | 2.85% | 1.10% | 3.0% | 68% | 21% |
| | 3.0.0 | 9.1% | 83.0% | 1.6 | 1.6% | 0.33% | 0.05% | 1.7% | 7% | 23% |
| AvalonEdit, other authors | 4.0.0's recipe | 19.7% | 71.1% | 5.7 | 8.6% | 7.70% | 2.90% | 8.3% | 70% | 6% |
| | 3.0.0's recipe | 8.8% | 75.1% | 2.2 | 1.0% | 0.60% | 0.00% | 1.8% | 2% | 12% |

- This is a trade, not a clean win: 4.0.0 is right less often and makes more wrong offers per request, in exchange for many more whole lines and more characters saved. The long-line cutoff was set to about 60% precision on purpose. On 2 public tuning repositories, the 20 long lines the gate scored 0.40 to 0.51 were exactly right 55% of the time and the 47 at 0.25 to 0.40 only 19%, so the shipped cutoff of 0.37 sits near that drop.
- Accessors did not fall much as a share of offers on the private repositories, 21% against 23%. Whole lines now mostly are not accessors, and accessors are a much smaller share of whole lines.
- A wrong line counts as wrong even when only its last word differs, so these numbers do not say how useful an imperfect line is.
- Earlier records used 1,500 stops, which weigh small files more. 3.0.0 scores 74.5% right there and 83.0% here with no change to the model, so numbers from different stop counts must not be compared.
- The private repositories had been scored in earlier rounds and were scored several times during this work, across networks and cutoffs, so they are not fresh. The gates and thresholds were fitted only on the 2 public repositories, and the cutoff was chosen from those.
- AvalonEdit rows are from models trained without it, with gates fitted on the same 2 public repositories.

Candidates, on those 2 public repositories, with next-token loss on the same tokenizer and the same 192-token windows: 3.0.0's GRU 3.23, GRU with a copy head 2.63 (10 MB), 4-layer transformer with a copy head 2.47 (8 MB quantized), 6-layer transformer with no copy head 2.43, 6-layer with a copy head 2.38 (18 MB quantized). The last was chosen because it had the most whole lines right. Keeping four candidate lines instead of one took four times the work and did not help once gated. 3.0.0's network under the new gate, without its local-copy mix, showed almost nothing, so the gain comes from the network.

Through the shipped C#, 129 requests on 8 KB of context, one thread: 4.0.0 takes 114 ms median, 263 ms at the 95th percentile and 300 ms at worst; 3.0.0 takes 19, 25 and 28 ms. The C# decoder and gate match the Python reference on 129 replayed cases, with every gate input within 0.001 on each line the model finished. The real window shows and accepts `Type targetType, object parameter, CultureInfo culture)` after `public object Convert(object value, `, and `artifacts/screenshots/code-assist-whole-line.png` records it. That window is driven by scripted typing: **nobody has used 4.0.0 at a real keyboard yet.**

The settings page now lists every installed version with its training date, size, scores, what it learned from and its network, read from the manifests. That list is checked in the real window with the feature off, and reading it selects nothing.

## Quick look for pictures and binary files, and the Markdown preview (2026-12-17)

Checked in a Linux container with the .NET 10.0.405 SDK and `EnableWindowsTargeting`. No WPF code ran: nothing here was seen on screen.

- `WpfStudio.Core`, `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors.
- `MarkdownPreviewParserTests` and `QuickLookTests` in `WpfStudio.Core.Tests`: 42 passed. They cover headings and their anchors, emphasis, links, pictures, reference links, code, quotes, nested and task lists, pipe tables with alignment, raw HTML kept as text, CRLF, a 300 KB file parsed in under a second, pathological emphasis, file-type detection by content, reading a real .NET assembly, hex rows, natural sorting, moving between pictures, zoom steps and sizes. Breaking the table test and the natural sort made 3 of them fail, as they should.
- `QuickLookShellTests` and `MarkdownPreviewShellTests` only compile here. They need Windows to run.

Checked by reading only: every binding, command, resource key and glyph in `QuickLookOverlay.xaml`, `MarkdownPreviewView.xaml` and the new lines of `ShellDocuments.xaml` and `MainWindow.xaml`; decoding off the UI thread with every picture frozen; the overlay and the preview being created only when first shown; the editor margin in the split view and the scroll following.

Not validated: anything on screen or by keyboard and mouse, zoom about the pointer, panning, the colour under the pointer, the clipboard, Show in folder, opening a PDF or font in its default app, theme brushes in the preview in both themes, how the preview follows scrolling in a long file, and pictures with unusual DPI or colour formats.

Later the same day: the Markdown preview this section describes was removed when the file-type work (PR #78) was merged with it, and `MarkdownPreviewParserTests` and `MarkdownPreviewShellTests` went with it. Markdown is previewed through the **Source / Split / Preview** bar instead, a picture opens in a tab of its own, and **Quick look** on that tab opens the overlay. `QuickLookShellTests` reach a picture that way now and passed on Windows, with the full window test.

## Format on save, code cleanup and .editorconfig (2026-12-17)

Checked in a Linux container with .NET SDK 10.0.405, building with `-p:EnableWindowsTargeting=true`. WPF cannot run there, so no window was opened.

| Check | Result |
| --- | --- |
| App, Core, Workspace and Shell test projects build | 0 warnings, 0 errors |
| Core: `EditorConfigTests`, `FormatOnSaveTests` and `SaveProtectionTests` (globs, cascade, `root`, `unset`, indentation, save whitespace, changed lines, generated files, the template, XAML preserve content, CDATA, comments and attribute values kept, unknown literals, formatter edits only for the exact text they came from) | 138 passed |
| Workspace: `CSharpCodeCleanupTests` (an `.editorconfig` changes the formatter's braces and indent size, usings, accessibility only at suggestion or above, syntax errors and generated files refused, changed-line spans) | 8 passed |
| Workspace: `SaveTextProtectionTests` (verbatim, raw, interpolated raw and UTF-8 literals with trailing spaces and tabs, CRLF inside a verbatim literal in an LF repository, a literal ending at the line end, comments trimmed but their line breaks kept, disabled `#if` code, syntax errors, a file type without a reader) | 6 passed |
| Workspace: `WorkspaceClientNotificationTests`, `XamlProjectAnalysisIntegrationTests` (the RPC interface gained two members) | 15 passed |
| Shell: `FormatOnSaveShellTests` (13 cases: changed lines, whole file, off, per-language switch, `.editorconfig` tabs, CRLF and final line break, editor settings fallback, a plain save that trims outside literals only and converts no line breaks, the trim setting with literals, syntax errors and an unreadable file type, generated files untouched, a charset that changes only once the file is written, solution cleanup that leaves out a read-only file and opens a file it could not write in a tab, cleanup of the active file, unsaved C# synchronized before XAML trusts project types, indentation conversion, settings round trip) | Builds; not run, because the shell tests need Windows |

Before this change the language worker's C# formatter already read `.editorconfig`, because MSBuildWorkspace loads it as an analyzer config document; the editor, the XAML formatter and saving did not. A workspace test now proves the C# part, and the shell reads `.editorconfig` itself for the rest.

A data-safety review ran the first version and found that a plain save with `trim_trailing_whitespace = true` and `end_of_line = lf` changed the text of a verbatim string literal, and rewrote every line break of a CRLF file. A save now reads where the file's literals, comments and preserved content are (C# with the Roslyn parser in the app's own process, XML and XAML with a small reader in Core), trims only outside them, converts no line breaks (Code cleanup does, outside them), trims nothing in a file it cannot read and says so, and writes generated files exactly as they are.

Review found that formatting XAML during a save or cleanup trusted the worker's project types without first sending it unsaved C# edits, so a just-added content attribute could be missed. It now synchronizes the open buffers within the save's time limit, as **Format document** does, and falls back to conservative formatting when that cannot finish.

The XAML formatter only reflows content it knows. A view without the WPF namespace is left as it is, which the first draft of the shell tests assumed otherwise; save formatting of a loose XAML file now uses the same framework rules as **Format document**.

Not checked: typing with an `.editorconfig` in the real editor, the status bar indicator and its menu, the settings page layout, **Ctrl+K, Ctrl+E** in the running window, and project or solution cleanup on a real solution.

## Regular expression workbench (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405, building with `-p:EnableWindowsTargeting=true`. WPF cannot run there, so no window was opened and no WPF code ran.

| Check | Result |
| --- | --- |
| `src/WpfStudio.App`, `src/WpfStudio.Core`, `tests/WpfStudio.Core.Tests` and `tests/WpfStudio.Shell.Tests` build | 0 warnings, 0 errors |
| Core: `RegexWorkbenchExplainerTests` (79 patterns across every construct: literals, anchors, class escapes and Unicode categories, character escapes, classes with ranges, negation and subtraction, greedy and lazy quantifiers, capturing, named, non-capturing, look-around, atomic and balancing groups, backreferences by number and name, inline options scoped and to the end of the group, comments, IgnorePatternWhitespace, ExplicitCapture, conditionals on a number, a name and a look-ahead; what is not understood is shown as it is; 5,000 nested groups stop before the stack runs out; backreference numbers too large for an int, and oversized or short numbers in quantifiers, group names, `\k<…>`, conditionals, `\x`, `\u` and class octals, explained without throwing) | passed |
| Core: `RegexWorkbenchEvaluatorTests` (groups by number and name with every capture, the engine's message and offset for an invalid pattern, `^(a+)+$` on 40 `a`s times out at 0.2 s and says catastrophic backtracking is likely while NonBacktracking finishes, cancellation, sample over 1 MB refused, more than 1,000 matches, replace and split, right to left; `$_` on 2,000 `a`s stopped at 1,048,576 substituted characters with a message instead of building 4 million, replacements under the limit equal to `Regex.Replace` left to right and right to left, a cancelled replacement stops) | passed |
| Core: `RegexWorkbenchCodeTests` (the literal at the caret: regular, verbatim, raw on one and several lines with CRLF, options on the next line, comments and interpolated strings skipped, refusals; the code writer's string form; what it writes read back by the literal reader, indented, for 11 patterns and all three forms, without compiling; the using directive; option rules, including every one of the 512 combinations the rules allow being accepted by the engine; saved expressions; the workspace state store round trip and the 64 KB cut; a pattern with a line feed written for a CRLF file reads back with its line feed in all three forms) | passed |
| All three Core classes together | 148 passed |
| Shell: `RegexWorkbenchShellTests` (11 tests: typing lists matches and groups and selecting selects the text; an invalid pattern shows the message and no matches; replace and split; the timeout message; disabled options and their reasons; the code forms and Copy; Insert at caret as one undo step with the using directive, on a real `EditorSurface`; insert needs a C# editor; saved expressions and the last pattern per workspace; the palette entries; opening the literal at the caret fills pattern and options, and outside a literal the status bar says so) | Builds; not run, because the shell tests need Windows |

The explainer tests failed on their first run (an escaped control character inside a class, `\x41` shown as itself, a repeated quantifier) until the wording was fixed, so they do test the output. The tests added after review (the replacement limit, a line feed in a CRLF file, oversized backreference numbers) failed with the fixes turned off (5 failed, 143 passed) and pass with them.

What the workbench remembers (the last pattern, options, replacement, timeout, up to 64 KB of sample and up to 20 saved expressions) is a JSON file per workspace under `%LOCALAPPDATA%\WpfStudio\regex-workbench`, named by a hash of the workspace path, through the same `WorkspaceStateStore` as bookmarks and search history. Patterns are not secrets and are stored as plain text; nothing goes in the repository.

Checked by reading only: every binding path, resource key, style and icon in `RegexWorkbenchOverlay.xaml` and the menu item; the overlay host in `MainWindow.xaml` (built the first time it opens, like the overlays above it); the editors' text kept in step with the view model, the match and error renderers.

Not validated, for a Windows machine: the overlay's layout and both themes, typing in the pattern and sample editors, the painted matches and the selected one, the error underline, selecting a match, group or explanation line, the focus when it opens, Esc, the Insert at caret button in the running window, and a catastrophic pattern while typing in the real window.

## Code Assist line model 3.0.0 (2026-11-05)

Line model 3.0.0 read 8 of the owner's public repositories plus `dotnet/wpf`, AvalonEdit and MaterialDesignInXamlToolkit, about 9 times as much source as 2.0.0, and was then fine-tuned on the owner's code. It has the same network and file size as 2.0.0, with a new tokenizer. Leading tabs now read as spaces for every line model, because nearly all training code uses spaces. See [Code Assist](docs/code-assist.md).

All rows use a 0.7 confidence gate, on code neither version trained on:

| Code | Version | Offers | Right when it offers | Wrong per 100 | Whole lines | Characters saved |
| --- | --- | --- | --- | --- | --- | --- |
| 8 private repositories, 1,500 stops | 3.0.0 | 11.0% | 74.5% | 2.8 | 1.4% | 1.9% |
| | 2.0.0 | 12.1% | 69.2% | 3.7 | 1.6% | 2.0% |
| 2 public repositories, 600 stops | 3.0.0 | 12.2% | 75.3% | 3.0 | 1.2% | 2.4% |
| | 2.0.0 | 15.7% | 74.5% | 4.0 | 1.5% | 3.2% |
| AvalonEdit, other authors, 600 stops | 3.0.0's recipe | 9.8% | 69.5% | 3.0 | 1.7% | 2.0% |
| | 2.0.0 | 8.5% | 51.0% | 4.2 | 1.2% | 1.0% |

- The AvalonEdit row is the reason to prefer 3.0.0, and it is the weakest evidence: one repository and 50 to 60 offers. That model was trained without AvalonEdit, so it is the same recipe as the shipped file rather than the shipped file itself.
- On the owner's code the two versions are about even. The accuracy gains are small enough to be noise, and 3.0.0 offers less often and saves fewer characters on the 2 public repositories.
- The candidate was fixed before its one run on the private repositories, but those repositories had been scored in earlier rounds, so they are not completely fresh.
- The 2 public rows were measured without the tab handling, and the private row with it. Only 2 of the 1,500 private contexts contained tab indentation.

Other candidates were tried and not chosen: more data with no fine-tuning, a larger network, and weighting the owner's code equally each epoch. Tuning how much the model copies from the file only moved along the same trade-off curve.

Through the shipped C#, on 26 stops in freshly written code: 3.0.0 offered 7 and 6 were right, at 17 ms median and 20 ms at worst; 2.0.0 offered 6 and 5 were right. The same file indented with tabs gave the same counts. `GoldenParityTests` compares C# with Python on 69 line contexts for each gated version, including tab-indented ones. A real-window run showed `set; }` for `public string Title { get; `, and `dotnet publish -r win-x64` carries all three line model folders. `tools/Publish.ps1` itself was not run; it parses, and its required files and license copies were updated.

| Suite | Result |
| --- | --- |
| CodeAssist | 42 passed |
| App | 1 passed, including the Code Assist scenario, and that scenario alone passed 3 of 3 |
| Shell | 863 of 866 in the full run: the known `AutomaticReloadAppliesOnlyToFilesWithoutUnsavedEdits`, plus `DeletedSourceDirectoryAndOverflowRequireReload` and `ClosedDictionaryDiskChangesReanalyzeConsumerEvenWithUnchangedTimestampAndLength`. Neither of the last two recurred in 6 runs alone or in 2 more full runs of the suite, which failed only the known test and, once, the known intermittent `WatchedModelChangeRestoresHealthyEditor` |
| Core, Runtime, Inspection | Only the 14 failures already known on this machine |
| Workspace, Database, NativeView, Preview, Profiling | All passed |

Not checked: use by a person at a keyboard, and whether the two newly seen Shell timeouts also occur on an untouched `main`.

## Pick up where you left off: reopening tabs per solution and Git branch (2026-12-17)

Written and checked in a Linux container with .NET SDK 10.0.405, building with `EnableWindowsTargeting`. No WPF code ran: no tab was reopened in a real window, no branch was switched under a running WpfStudio, and the settings page was never shown.

| Suite | Result |
| --- | --- |
| Core, `SessionRestoreTests` | 25 passed, natively |
| Shell, `SessionRestoreShellTests` (8 tests) | Compiles; not run, because Shell tests need Windows |
| App | Compiles with 0 warnings and 0 errors; not run |

What the native tests cover: sessions kept per workspace and branch and read back as written (a branch name's case counts, a workspace path's does not), the latest of overlapping saves winning with no temporary file left, an unreadable file read as no session, forgetting a workspace's sessions on every branch and no other's, pruning after 90 days with the clock passed in, keeping at most 40 tabs (the active, pinned and most recently used, in order), skipping missing files and falling back to the most recent tab when the active one is gone, a saved line and column clamped into changed text with Windows line endings, the status and branch messages, which command lines keep the tabs closed, the branch read from `HEAD` (a detached HEAD has none) including a worktree's `.git` file, and the settings defaults. Three of them were seen failing with the trimming and the line-ending handling taken out; taking out the stale-save check did not make the overlapping-saves test fail, so that check is covered by reading only.

What the Shell tests cover, once Windows CI runs them: tabs come back in order with the active one in front and its caret placed; a missing file is skipped and counted; with the setting off nothing comes back until Reopen last session's tabs; a branch switch offers the other branch's tabs and Reopen brings them back; Keep current tabs leaves the tabs; no question while a tab has unsaved changes; reopening never closes a tab with unsaved changes; and Forget leaves nothing to reopen. They set the workspace directly and call the branch check instead of waiting for the file watcher.

Checked by reading: the new settings view uses only `Card`, `SectionLabel`, `Caption` and the `CheckBox` default style from `StudioTheme.xaml`, and the `BorderBrush` brush, as `FormattingSettingsView` does; its bindings (`Session.ReopenTabsOnOpen`, `Session.KeepTabsPerBranch`) are public read-write properties of the shell's `Session`; the Window menu item binds `Session.ReopenLastSessionCommand`; the palette icons `Restart`, `Trash` and `Git` exist; no shortcut was added.

Not validated, to do on Windows:

- Opening a solution: that the tab in front appears first with focus, that the dock shows the tabs in their saved order, that the others arrive without stealing focus or the caret while you type, and that the scroll position comes back.
- Start-up with the last solution (since 2026-12-22 only with **Reopen the last solution when WpfStudio starts** on): that the session runs after the layout is restored and sets the carets, pins and tab in front of the files the shell reopened.
- Closing a solution and closing WpfStudio: that the tabs and carets as they were are what comes back.
- A branch switch from the Git pane and from a terminal reaching the file watcher once, the question in the status bar, and both palette answers.
- The two settings toggles on the Files and saving page.
- The 8 Shell tests.

## Know where you are: navigation bar, peek definition, tab commands and recent locations (2026-12-17)

Checked in a Linux container with .NET SDK 10.0.405, building with `EnableWindowsTargeting`. No WPF code ran: the bar, the peek card, the tab menu, the pin glyph and the Recent locations list were never shown.

| Suite | Result |
| --- | --- |
| Workspace, `NavigationBarTests`, `XamlElementPathTests`, `TypeMembersTests` and the existing `SyntaxOutlineTests` | 29 passed, natively |
| Core, `TabsAndLocationsTests` | 7 passed, natively |
| Shell, `NavigationAndTabsTests` (9 tests) | Compiles; not run, because Shell tests need Windows |
| App and App.Tests, including `PeekCardTests` (1 test: the card follows its model after its popup closes and reopens) | Compile with 0 warnings and 0 errors; not run |

What the native tests cover: the type and member lists of nested and partial types, of types of one name in different namespaces, records, top-level statements, `#region` and `#if`, a file with syntax errors and a caret outside every type; members other partial parts and base types declare, from a real compilation; the XAML element path on well-formed, unsaved and broken markup, falling back to the last good tree; which tabs each close command closes around pinned ones; the closed-tab stack; and how recent places merge, shift with edits and are forgotten.

Checked by reading: every `StaticResource` and `DynamicResource` key the new XAML and code use exists (`DockBoolVisibility`, `DockPresence`, `BooleanToVisibility`, `ToolbarButton`, `ToolbarToggle`, `IconButton`, and the brushes `EditorBrush`, `RaisedBrush`, `BorderBrush`, `StrongBorderBrush`, `AccentBrush`, `TextBrush`, `MutedBrush`, `SubtleBrush`, `GutterTextBrush`, `EditorSelectionBrush`); every glyph named exists; every binding path is a real property; no binding is two-way to a read-only property; the tab menu binds through the tab's `LayoutItem` (`Model`, `LayoutElement.Root.Manager.DataContext`) as the dock's own tab template does; and the four new shortcuts are bound nowhere else in the window, the editor or a menu access key.

Not validated, to do on Windows:

- The navigation bar: that it shows above C# and XAML editors only, follows the caret after a pause without asking the worker while typing, lists dimmed members of other parts and base types after a separator, opens their files, and hides with its setting.
- **Alt+M** opening the member list with its filter focused, and the arrow keys, Enter and Esc in that list.
- The XAML path: selecting a start tag, the children lists, and the faded path while the markup is broken.
- **Alt+F12**: where the card sits under the line, that it moves with scrolling and hides when its line leaves the view, highlighting and the selected name, the list of several definitions with Alt+Up and Alt+Down, Enter, double-click and Esc, the card for a name declared in an assembly, and that typing in the file closes it.
- The tab menu on a real tab, the pin glyph, pinned tabs moving before the others in each tab group, and pins coming back when the solution is opened again.
- **Alt+Shift+T** restoring the scroll position as well as the caret.
- **Ctrl+Shift+,**: the two lines of code under each place in the palette, and filtering them.
- The 9 Shell tests and `PeekCardTests`.

## Manage user secrets (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405, building with `EnableWindowsTargeting`. No WPF code ran: the overlay, the Build menu item and the palette entry were never shown.

| Suite | Result |
| --- | --- |
| Core, `UserSecretsTests` (26 tests, 71 cases with the theory rows) | 71 passed, natively. With the changed-on-disk check, the malformed-file guard and the placeholder rule turned off, 14 cases failed as they should |
| Shell, `UserSecretsViewModelTests` (21 tests) | Compiles. The Shell project needs the Windows desktop runtime, so it was not run as a project; the same test file, compiled against the overlay's view model files without WPF in a throwaway project outside the repository, passed 21 of 21. With the copy status quoting the value and Save always overwriting, 4 failed as they should. The 4 tests that hold a save, a move or an enable half-way (a store whose write waits for the test, a review left open) and try to edit, add, delete, undo, reload, close and switch project meanwhile, or close the workspace, failed 4 of 4 against the view model before the table was locked during writes |
| App, Shell.Tests, Core.Tests | Build with 0 warnings and 0 errors |

Every test points the secrets root at its own temporary folder (`UserSecretsLocation` takes the root; the shell's `UserSecretsRoot` can be set the same way); none reads or writes the user secrets folder of the machine. Where the root is on a real machine is tested through `UserSecretsLocation.DefaultRoot` with a fake environment.

Where a secret value goes, all of it checked by reading every string that reaches a status, an error, a dialog or a review, and by the Shell test `NoStatusErrorDialogOrReviewTitleHoldsASecretValue`, which drives add, a refused key, copy, delete, undo, save, a conflict, reload, two moves and a malformed file and then searches every status, error, confirmation, review title and note for the values:

- `secrets.json` under the user secrets root, written by `UserSecretsStore` through `AtomicFile` (its temporary file sits beside it and is gone after the move; outside Windows the file and folder are made private to the user).
- The overlay's view model while it is open (rows, the last read file, deleted rows for Undo, the add box, the appsettings rows), and the screen when a value is shown. Closing the overlay clears all of it. The changed-on-disk check keeps a SHA-256 of the file in memory, not the text.
- The clipboard, only on **Copy value**.
- For **Move to user secrets**, the change review shows the appsettings diff, which holds the value being removed from that file. The value was already in the repository's file; local history may still hold earlier versions of that appsettings file, as it holds any workspace file, while `secrets.json` is never kept (it is outside the workspace and excluded by name).
- **Open file** puts the raw file in an editor because the user asked; from then on it is an ordinary open file (unsaved edits go to the editor's crash recovery folder in the profile, as for any file).

Not reached by a value: the status bar, the Output pane and the log (`GuardAsync` reports exception messages, and every message here names keys, files or lines; parser messages that can quote a character are replaced by "not valid JSON near line N"), confirmations, review titles and notes, workspace state, and the project folder (only the emptied appsettings file and the project file change there).

Checked by reading: every `StaticResource` key the overlay uses exists (`OverlayCard`, `Card`, `Caption`, `SectionLabel`, `IconButton`, `QuietButton`, `AccentButton`, `ActivityBar`, `BooleanToVisibility`, `Presence`, and the overlay's own `KeyText` and `RowButton`), every `DynamicResource` brush is in `StudioTheme.xaml` (`OverlayBrush`, `BorderBrush`, `AccentBrush`, `MutedBrush`, `DangerBrush`, `DangerSoftBrush`, `WarningBrush`, `WarningSoftBrush`, `CodeFont`), every icon exists in `Glyph` (`Braces`, `Close`, `FolderOpen`, `Refresh`, `Save`, `Plus`, `Restart`, `Eye`, `Copy`, `Trash`), every binding path is a public member of `UserSecretsViewModel` or its row types with a public setter where the binding is two-way, and the host in `MainWindow.xaml` is built lazily like the hosts around it.

Not validated, to do on Windows:

- The overlay itself: layout at the default and a small window size, the masked and shown values, editing in place, the editable key box offering appsettings keys, Enter in the value box, Esc, and focus.
- **Build > Manage user secrets…** and the palette entry opening it on the current project; switching projects in the list, with and without unsaved changes.
- Enable user secrets and Move to user secrets through the real change review, and the project model refreshing afterwards.
- That a WPF app reads the saved `secrets.json` at `%APPDATA%\Microsoft\UserSecrets\<id>\secrets.json`, and that `dotnet user-secrets list` shows the same keys.
- **Open file** opening the file in an editor and the overlay closing.
- The table, the project list and the footer commands greyed out while a save, move or enable runs, and enabled again after.
- The 21 Shell tests, as a project.

## Code Assist, experimental and off by default (2026-11-03)

**Settings > Experimental** adds Code Assist, which ranks C# member completions with small local ONNX models, and separately offers line suggestions. See [Code Assist](docs/code-assist.md).

| Check | Result |
| --- | --- |
| Off by default | Started the built `WpfStudio.exe` on a sample project with an empty data folder: neither ONNX Runtime library was loaded, and the saved settings said `Enabled: false`. A settings file older than the feature also leaves it off (test) |
| C# port against the training code | Features, scores, tokens and generated lines match Python's on the golden cases (`GoldenParityTests`) |
| Quality through the C# path | All 2,012 held-out cases replayed: 2.0.0 gave top-1 42.10%, top-5 79.87%, MRR@5 0.5610 and 1.0.0 gave 41.95%, 80.72%, 0.5646, the same as the sandbox's report |
| Speed | Release build, one thread on the Ryzen 9 5900X: 0.27 ms median and 0.67 ms p95 on those cases; 8.7 ms for 1,500 names; line suggestions 5.5 ms median and 26 ms at most over 200 requests |
| Real window | Settings page, Roslyn's list in the real popup, stars, selection, filtering, commit through Roslyn's change, line suggestion taken with Tab, and turning it off (`WPFSTUDIO_TEST_CODEASSIST_ONLY=1`, and in the full smoke test) |
| Publish | `dotnet publish -r win-x64` carries `onnxruntime.dll` and all model folders. `tools/Publish.ps1` itself was not run |

| Suite | Result |
| --- | --- |
| CodeAssist | 36 passed (new) |
| App | 1 passed, including the new scenario |
| Shell | 837 of 838 on the final code: only `AutomaticReloadAppliesOnlyToFilesWithoutUnsavedEdits`, already failing on main on this machine. One earlier run also failed the two known intermittent tests `BindingNavigationAndExplicitFixes` and `WatchedModelChangeRestoresHealthyEditor`, which passed when rerun |
| Core, Workspace, Runtime, Database, NativeView, Preview, Inspection, Profiling | Ran before the final engine fixes, which touched only `WpfStudio.CodeAssist`. Only the failures already known on this machine, plus one race in the smoke test's own read of `ready.json`, which did not recur |

Not checked: use by a person at the keyboard (the real window was driven in-process, because desktop tools could not target a dev build without seeing other windows), and a suggestion's usefulness in real editing.

### Line model 2.0.0

Line model 1.0.0 suggested gibberish in the editor: for `public string Title { get; ` it offered `Heapab.Next\"><TextBlock Text=\"{Binding Name}\" />");`. It was replaced after finding three causes:

- **Too little to go on.** It was small and trained on one repository. Version 2.0.0 has 2.4M parameters and a 4,096-token vocabulary, and trained on 8 public repositories. Its file is 9.7 MB, against 2.3 MB.
- **It always guessed.** A line now stops before the first token the model is less than 70% sure of. The gate and the model were chosen on 2 public repositories it never trained on, before any test run.
- **Two decoding bugs.** A carriage return reached the model, which trained on bare newlines, and a caret after a space left it on a lone space token it had rarely seen. Both are fixed for both versions. The older evaluation could not catch the second, because it only stopped right after words and some punctuation, so `evaluate_lines.py` now stops where ghost text can really appear.

| 1,500 stops, 679 files, 8 private repositories never trained on | Offers | Right when it offers | Wrong per 100 | Whole lines | Characters saved |
| --- | --- | --- | --- | --- | --- |
| 2.0.0 | 12.1% | 69.2% | 3.7 | 1.6% | 2.0% |
| 1.0.0 as first shipped | 82.2% | 1.5% | 81.0 | 1.1% | 0.4% |

An earlier run on these repositories, before the second bug was found and using the older stopping points, was seen before this one. It changed nothing except prompting the search for that bug; the gate was chosen on the public repositories alone. On 19 places in freshly written code, through the shipped C#, 2.0.0 offered 3 suggestions and all 3 were right, at about 20 ms; 1.0.0 offered 15 and 2 were right. `GoldenParityTests` compares C# with Python on 66 line contexts for 2.0.0. The real-window scenario failed once, right after a rebuild, with its message not captured, then passed 8 runs in a row and in the full smoke test.

## Element properties (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran here.

- `XamlPropertyGridTests` (Core tests): 45 passed. They cover finding the element at the caret (content, the end of a tag, a property element standing for its owner, a caret outside every element, text that is not well formed), the parent Grid's row and column counts from definitions and from the `RowDefinitions="Auto,*"` shorthand, the editor chosen for each type and the bounds of `Grid.Row` and its kin, the order of the rows and their groups, invariant numbers under a German culture, `NaN` and `Infinity` refused, thickness and corner radius in their shortest form, hex and named colours, resource references, and the planned edits: replace, add on one line, add on its own line with the same indentation (CRLF), remove with its leading space or line, escaping, a property set with element syntax refused, and an element changed or moved underneath refused and found again. With the start-tag check or the multi-line layout removed from the planner, the stale-element and own-line tests failed.
- Compile only: the App (0 warnings, 0 errors) and the Shell tests. `XamlPropertyGridShellTests` (6 cases, first run on Windows CI): opening on the caret's element with set properties first and the right editor for each row, the palette entry and the native preview hidden while open; an enum, a boolean, a thickness (one box, then four, written in short form), a brush, Auto and a bounded Grid.Row each written as one undo step, and refused values writing nothing; Reset; a caret outside every element opening nothing and saying why in the status bar; Parent, Previous and Next moving the caret; and an element changed underneath refused, read again, then edited.
- Checked by reading: every style, brush, converter and glyph the overlay uses exists (brushes in both themes); every binding path names a public member of the row or overlay view model, and every two-way binding has a setter; F4 is bound nowhere else in the window, the editor or the menus (only Alt+F4, which the system handles); the overlay host is built only when first opened.

Not validated, and to be checked on Windows: the overlay's look in both themes, focus and keyboard order, Esc returning the focus to the editor; each editor in a real window (the three-way boolean segments, the number boxes' input filter, the font dropdown's list filling in, the colour swatch); undo in the real editor after several changes; the language worker's property list for a project's own control; and the list's scrolling speed for an element with a few hundred properties.

## XAML accessibility checker (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran here: the rules run in the language worker, which needs no desktop runtime, and everything else only compiled.

- `XamlAccessibilityTests` (Workspace tests): 147 passed. Each rule WSA001–WSA010 is checked on markup that should report and on markup that should stay silent (templates, styles, resources, collapsed or covered elements, `mc:Ignorable` content), every fix is applied and its result compared, and turning a rule off or changing its level is honoured. Expected contrast ratios were computed by hand from the WCAG formula.
- `XamlAccessibilityTimingTests`: the rules alone, on a fresh parse each run, take a median of about 0.4 ms for a 300-element view and 5–6 ms for 3,000 elements in Release (about 1 ms and 11–14 ms in Debug under xUnit). The test fails above 3–5 ms and 40–50 ms. `XamlInspectionTests` and `XamlProjectAnalysisIntegrationTests` still pass.
- `AccessibilityTests` and `AccessibilityReportRunnerTests` (Core tests): 35 passed — contrast, colour parsing, settings round trip, an unreadable settings file kept before Save replaces it, the report text, retries, a project that fails, and Stop.
- The checker was run once over the application's own XAML, before the review fixes: 58 findings, among them Alt+W given twice in the title bar menu and caption buttons with only a glyph. The new overlay has none.
- Review of the pull request found faults in the fixes and in one rule, each now covered by a case that fails without its fix. A name that was present but empty was written a second time. "Put it in a Button" could change what the application does: a handler that reads its sender, other mouse buttons or a press, the wrong one of two handlers, a binding that read the element's own DataContext, and the default Button's chrome, size and foreground. It is now offered only for one left click on release whose handler ignores its sender, on an element without a DataContext of its own, and writes a Button that draws nothing of its own. A name on a window or a panel no longer hid the findings inside it. The ignore comment adds no text under `xml:space="preserve"`.
- Compile only: the App, the Shell tests (palette entries, settings saved and read back, an unreadable settings file named on the page and kept on Save, designer preview hidden while the overlay is open, the report without a solution) and the App tests. Checked by reading: every resource key, style and glyph the overlay uses exists, and every binding path names a member of its view model.

Not validated, and to be checked on Windows: the overlay's look, focus and keyboard order; the palette commands in a real window; the native designer preview hiding and returning; a report over a real solution, its progress and Stop; the report opening as a read-only document; and Copy as Markdown reaching the clipboard.

## Import SVG as XAML (2026-12-17)

Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran here: the converter is in Core and ran natively, everything in the App only compiled.

- SvgImport tests (Core tests): 162 passed. They cover path data parsing and writing (every command, implicit repeats, arcs with zero or too small radii, errors that keep what came before), shapes, transforms, colours, the CSS cascade, `<use>` and its cycles, gradients, clip paths, strokes and dashes, units, and the three outputs on a set of sample files. Three changes were each seen failing tests and then undone: dashes not divided by the stroke thickness, the `F1` nonzero marker left out, and `<use>` cycles followed (`Failed!  - Failed:    20, Passed:   137`).
- Review found that path data filled overlapping shapes together (two identical even-odd rectangles drew nothing) and that a clip path's children were filled together under the first child's rule. Path data is now withheld when two filled shapes may overlap, and such clips are written as a union of `CombinedGeometry`. With the converter as it was, the new cases fail (`Failed!  - Failed:     4, Passed:   158`); with the fix all 162 pass.
- Compile only: the App and `SvgImportTests` in the Shell tests (every output of the samples loaded by `XamlReader`, a frozen DrawingImage with its foreground bound to the hosting control, the preview, conversion as the source and options change, prefill from an SVG document or the clipboard, Insert at caret as one undo step, Save as resource dictionary, nothing saved or copied while a change of form is converting, and a file too large refused). A sample with a united clip path was added to the ones WPF loads.
- Checked by reading: every resource key, style and glyph the overlay uses exists, every binding path names a member of its view model, and the overlay host in the main window is lazy like the others.

Not validated, and to be checked on Windows: the Shell tests above; the overlay's look, focus and keyboard order; the preview of each output on light and dark; Insert at caret and undo in a real editor; the save dialog; and generated XAML pasted into a real project and shown in the designer.

## Memory profiler: snapshots, grouping and sunburst (2026-10-04)

A fifth view, **Snapshots** (Ctrl+5), keeps every capture of the session as a summary. It charts the selected process's private bytes and working set live with each snapshot marked, and compares the newest capture with the previous one of the same process automatically (or with a pinned baseline). The comparison shows every type's change as a diverging bar with a trend line across the snapshots, and flags types that grew in every snapshot; those also become a High-severity finding when they are application types. The empty workbench shows the live chart as soon as a process is selected. The type view's **Instances** tab groups instances by retention path, exclusive owner, generation or value: identical strings, arrays and field values form duplicate groups that report the bytes the extra copies waste. **Retention** adds a sunburst of the dominator tree whose drill-in stays in step with the tree and breadcrumb. One right-click menu now serves every object and type list and graph nodes. The command palette has memory entries. Export writes a self-contained HTML report, or JSON for a `.json` name. The largest-owner list keeps an application object that wraps a framework buffer (a page and its `byte[]`), so the browser opens on the page.

| Suite | Result |
| --- | --- |
| Profiling | 27 passed (4 new grouping, sunburst and top-retainer cases; the live-fixture test adds retention and value grouping) |
| Shell | 543 passed (2 new memory view-model cases, palette entries); one earlier full run had a single failure that did not reproduce in the next two full runs or in six repeated memory-suite runs |
| Loaded WPF app (`WPFSTUDIO_TEST_MEMORY_ONLY`) | Passed; screenshots at 1880×1120 |
| Loaded WPF app (full) | Passed, with zero binding errors |

The WPF check adds the live chart before capture, a right-click menu, retention and value grouping (three pages on one static path; three identical payload arrays), the sunburst, and the Snapshots view across three captures with steady growth, in both themes. Process-memory sampling runs only while the profiler is visible.

## XAML abbreviations (2026-12-17)

**WPF > Expand XAML abbreviation** (Alt+Shift+E) replaces the abbreviation that ends at the caret, or the selected one, with the markup it describes, and **WPF > Wrap with XAML abbreviation…** (Alt+Shift+W) puts the selected elements, or the element at the caret, inside the innermost element of one. The language, the parser, the expander and the search for the abbreviation and the element are in `WpfStudio.Core/Wpf/XamlAbbreviation`.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: no menu, prompt, key binding, snippet session or editor was seen.

- `XamlAbbreviationTests` in `WpfStudio.Core.Tests`: 186 of 186 pass (counting each row of a theory). They cover every operator and their mixes, climbing past the top, repeats with every numbering form, attributes with quotes, spaces and markup extensions, bindings, escaping of text and values, each family of content property, grid rows and columns and the `@` forms, short names against real names, prefixes and property elements, 34 malformed abbreviations with the message and position of each, the abbreviation after markup on the same line, the element at a caret, wrapping one and several elements, the element that starts at the caret winning over one that ends there, and grid definitions counting towards the element limit (those two failed before their fixes after review). With three pieces of the code changed on purpose (climbing past the top, the refusal inside an attribute value, escaping `>` in text), five of them failed.
- Compiled only, not run: `WpfStudio.App` and `WpfStudio.Shell.Tests` (0 warnings, 0 errors), with 10 new tests in `XamlAbbreviationShellTests`: expanding at the caret replaces only the abbreviation and is one undo step, an empty value is a tab stop typed into in place, indentation follows the line, without an editor the file's own indentation is used and the caret goes to the first empty value, a bad abbreviation changes nothing and reports the position, wrap keeps the selection inside the innermost element as one undo step, wrap without a selection takes the element at the caret, the commands change nothing outside XAML, and the palette lists both with their keys.
- Checked by reading: the `Braces` icon and the command names bound in `ShellTitleBar.xaml` and `MainWindow.xaml`; that no other window key binding uses Alt+Shift+E or Alt+Shift+W; that the snippet body escapes `$` the way `SnippetCatalog.Parse` reads it.

Not validated: any of it on Windows; the shell tests above; that the editor's snippet session replaces the selected abbreviation in one undo step and stops at each empty value as the shell tests expect; Alt+Shift+E and Alt+Shift+W reaching the window from inside the editor and not opening a menu; the prompt's text laid out in its dialog; very long expansions in the editor (the expander stops at 10000 elements).

## Memory profiler redesign (2026-10-03)

The memory workbench now has four linked views and a docked object browser. **Overview** shows headline numbers, heap generations, automatic findings, a namespace/type treemap, the largest owners and baseline growth. **Types** has a grouped type list and, for each type, a retention-path Sankey and its instances. **Retention** pairs a dominator tree with a drill-down treemap. **Graph** is a vertical retention graph with on-demand expansion and a full minimap. The browser has an expandable, collection-aware field tree, back/forward history, why-alive chains, keeps-alive breakdowns and the cleanup simulations. The [memory guide](docs/memory-profiler.md) describes each view, finding and bound.

The worker adds bounded queries for dominator pages, retained composition, retention flows, object children and graph neighbours. Insights are computed at capture. These cover closed WPF windows, disposed-but-referenced objects, objects held only by event handlers, finalizer-only objects, duplicate strings, sparse reference arrays, LOH usage and fragmentation, and pinning. Growth since the baseline is computed in the UI. Static fields are presented as roots throughout, instead of the runtime holder arrays that store them. Two statics stored in the same holder now produce two separate root paths, so the fixture's page reports both the cache and the event subscription.

| Suite | Result |
| --- | --- |
| Profiling | 23 passed (9 new exploration/insight cases) |
| Shell | 541 passed (3 new memory view-model cases) |
| Loaded WPF app (full) | Passed, with zero binding errors |
| Loaded WPF app (`WPFSTUDIO_TEST_MEMORY_ONLY`) | Passed; screenshots at 1880×1120 |
| Runtime | 21 passed; `UnicodeAndControlCTravelThroughThePseudoconsole` timed out (known non-interactive-session issue, also on `main`) |

The WPF check covers real capture, every view in both themes, the static-cache and static-event Sankey branches, collection expansion in the field tree, graph expansion and focus, both cleanup estimates, baseline growth and a 460-DIP docked height. Screenshots are `artifacts/screenshots/memory-*.png`. These automated rendering and command checks do not establish physical pointer or keyboard gesture acceptance. Large-heap layout and inspection timings have not been measured yet.

## Structural search and replace (2026-12-17)

**Edit > Structural search and replace…** finds C# code by its shape, such as `$x$ == null`, in the current file, the current project or the whole solution, and rewrites every match, or the chosen ones, through the change review. The language worker reads the pattern, matches syntax trees and computes the edit; the overlay lists the matches by file and keeps up to 20 named searches for each workspace.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: no window, overlay, menu or change review was seen.

- Workspace tests of this change pass: `StructuralSearchTests`, 138 of 138, on in-memory solutions. They cover how a pattern is read and where its errors are, the kind each placeholder may take, every example the overlay offers, a placeholder that appears twice, runs of arguments, parameters and statements, several statements in a row, nested and overlapping matches, modifiers and attributes, text, literal and type constraints, code under a false `#if`, scope, generated files, the limit, cancellation, comments kept in a replacement, parentheses added only where precedence needs them, formatting of the replaced code, chosen matches, files changed or matches gone since the search, and the hash each edit expects.
- Seen failing without the code they test: with the parentheses rule turned off and the guard for `\u` escapes removed from the quick text check, 9 of those tests failed; they passed again with the code restored.
- A review found four ways a replace could change code it was not asked to: `$name$` inside the matched code (a string such as `"$price$"`) was read as a placeholder; several statements replacing the unbraced body of an `if` or loop left all but the first outside it; removing brackets could run two operators together (`-(-a)` written as `--a`); and a chosen match in a file edited since the search was found again by a key that an identical match could have taken over. Chosen matches in such a file are now left out and reported. 24 new cases cover them; 16 of them failed with the code before the fixes (the others check what must not change, such as a labelled statement or Replace all).
- On Windows `TheResultIsFormattedWithTheFilesRules` failed: the formatter wrote the machine's line break into an LF file. The formatter now gets the file's own line ending. `TheReplacementUsesTheFilesLineEndingsWhateverTheMachine` checks a CRLF and an LF file; its CRLF case fails here without the fix, its LF case on Windows.
- On Windows `SavedSearchesAndTheLastSearchRoundTripPerWorkspace` failed too. The fault was in the test: it chose the current-project scope with no project file in front, so Find stopped before it kept the last search. It failed the same way here, in the project described below, and passes with a project file in front.
- `WpfStudio.App` and `WpfStudio.Shell.Tests` compile with 0 warnings and 0 errors. 17 of the 18 new tests in `StructuralSearchViewModelTests` also ran here, in a throwaway net10.0 test project that compiles the view model with them, and pass; the palette test needs the shell and was not run. They use a fake host and cover the placeholder table as a pattern is typed, a changed kind, text and type constraints, a replacement that names an unknown placeholder, the examples, results grouped by file with one request per project, the limit, the current-file scope, opening a match, a replace that goes to the change review and writes nothing before it is accepted, a pattern changed since the search, a worker error, saved searches across two view models on a real store, the limit of 20, and the palette entry with the designer's native preview.
- Checked by reading: every resource key, converter, icon name and binding path in the new XAML, and that the shared files only gain lines at their anchors.

Not validated: any of it in the window; the palette shell test; the worker over a real MSBuild solution (the engine entry points were only compiled); **Ctrl+Enter** inside the multi-line pattern box; a replace large enough to open many files; timings on a large solution.

## Memory investigations (2026-10-02)

The first profiling update adds an independent **Tools > Memory profiler** workbench: full Windows dump loading, immutable live snapshots, type/baseline comparison, captured fields and delegate targets, GC-root paths, dominating owners, a draggable/zoomable object map, exact-slot and all-removable-owner cleanup simulations, and JSON investigation export. The [memory guide](docs/memory-profiler.md) records the supported inputs, semantics and budgets; the [suite design](docs/profiling-suite-design.md) keeps counters, CPU, async, database, File I/O and Windows-event collectors in the remaining roadmap.

Real fixtures establish modern .NET 10 x64 and .NET Framework 4.8 x64/x86 live capture and full-dump analysis. The x86 worker is also published self-contained and exercised through the same client routing used by the application. Native 64-bit WOW64 subsystem dumps of 32-bit targets receive explicit recapture instructions; they are not accepted as ordinary x86 managed dumps.

Graph tests cover shared ownership, parallel slots, multiple roots, cycles, dependent handles, permanent frozen roots/fields, incomplete data, a 100,000-object chain, and 100 randomized graphs against an independent reachability oracle. The real modern fixture confirms that frozen string literals remain rooted and are excluded from reclamation. Worker shutdown waits for native snapshot/file-handle cleanup and leaves the target running; the IPC tests delete an opened dump immediately after session disposal. Failed/cancelled replacement captures retain the previous successful investigation.

Regression verification used the solution suites and targeted reruns after corrections:

| Suite | Result |
| --- | --- |
| Core | 231 passed |
| Database | 41 passed |
| Workspace | 607 passed, 1 SDK-specific case skipped |
| Runtime | 22 passed |
| Native view | 61 passed |
| Preview | 253 passed |
| Inspection | 216 passed |
| Shell | 538 passed; all 7 memory cases also rerun with packaged workers |
| Profiling | 14 passed |
| Loaded WPF app | Passed, with zero binding errors |

The WPF check uses real capture, shared-root and exclusive-release estimates, field/root display, fit/zoom/focus commands, baseline growth, docking reuse, and both themes. It verifies the inspector in a short docked workbench; the focused branch constrains the pane to 460 DIPs to reproduce that case. Captures are under `artifacts/screenshots/memory-*.png`. These automated rendering/command checks do not establish physical pointer/keyboard gesture acceptance.

The Release self-contained portable publish includes x64 and x86 profiling workers, their dependencies and license inventory, and the new guides. Graph estimates describe managed collection eligibility, preserve shared/permanent ownership, and do not forecast OS working-set reductions. Large-heap performance, native allocations, saved heap-index reloading and automated lifetime-based leak ranking remain future acceptance work.

## Find unused code (2026-12-17)

**Code > Find unused code…** finds types and members nothing in the solution's C# or XAML uses. The language worker collects the candidates once per search, reads each project's documents once (only tokens whose text names a candidate are bound), takes XAML uses from the same scan Find references and CodeLens use, and resolves element types, property elements, attached properties, `x:Class`, qualified names in values and setters itself. The shell asks project by project for progress; the requests of one search share that work in one session.

What was checked on Linux (the WPF shell cannot run here):

| Check | Result |
| --- | --- |
| `UnusedCodeFinderTests`, `UnusedCodeXamlTests`, `UnusedCodeRemovalTests` (in-memory solutions with WPF reference assemblies) and `UnusedCodeIntegrationTests` (a real worker on a WPF project with XAML) | 89 passed |
| The same tests with the XAML resolution, the Toolkit follow-back, the reflection hint, interface implementations, linked-file projects, the missing-reference check and the partial-method rule turned off | each turned-off rule failed its tests |
| `UnusedCodeViewModelTests` (Shell) | builds; runs on Windows only |
| This repository's own `WpfStudio.sln`, 47 projects, 4 cores shared with other builds | loaded in 31 s; the search, sent project by project as the shell does, took 42.5 s; one request for the whole solution took 22.0 s; both judged 15,859 declarations and listed the same 1,338 |

On this Linux machine the WPF projects load without their Windows Desktop references, so the worker reports that they do not compile completely and lists nearly everything they could use as probably unused (2 unused, 3 used only by tests, 1,333 probably unused). Before that check existed, the same run listed members of `IdeMcpHost` and Toolkit `partial void On…Changed` methods as unused, because their interfaces and generated parts could not be seen: those are the false reports it now prevents. The numbers on Windows, with the solution built, are not measured here.

Limits: a declaration used only from outside the solution (another repository, a plugin loaded by name, XAML loaded at run time from elsewhere) is not seen, which is why public members of libraries are off by default; uses through `dynamic` or an unresolved name make a declaration only probably unused; the change review cannot delete files, so a file emptied by Remove stays with a note.

## Real-solution application resources and Window ancestry (2026-09-29)

Loading the user's ColtonStack solution and `Views/MainWindow.xaml` through the actual WPF shell reproduced `Cannot find resource named 'Brush.Background'` in Source mode. Compiled mode rendered successfully. Source mode was not loading the compiled `App.xaml` dictionary, which merges the application's theme. After enabling those resources, the source preview also reported unavailable `AncestorType=Window` bindings because the root Window had been replaced with a ContentControl.

Ordinary source previews now load the selected built application resources without constructing or starting the project's App. Libraries with no application resource continue with an informational diagnostic. Source Windows retain a real hidden Window surface, preserving attached behaviors, chrome objects, ancestor bindings and authored source mapping. The existing source host can refresh with the same application resource identity. Settings expose the application resource path for source previews and invalidate the preview when it changes.

The real solution was loaded from both `.sln` and `.slnx`. Final verification used the exact packaged workspace and preview hosts: Source and Compiled modes both rendered, with zero missing-resource and zero missing-Window-ancestor diagnostics. Both modes still have 42 binding diagnostics with unavailable runtime sources because the application assigns its root DataContext during startup. The preview now explains missing root data in its status; it neither starts application services nor hides individual binding failures. ColtonStack source files were not edited or saved.

The desktop Computer Use helper failed to initialize (`failed to write kernel assets`), including after reset. Reproduction instead used the real loaded-shell integration harness, its normal workspace/open-document/designer commands, and rendered UI captures. This verifies application behavior, not physical mouse/keyboard input. The reusable opt-in check is documented in [preview dependency troubleshooting](docs/xaml-preview-dependencies.md#reproduce-a-real-solution-locally).

Final checks:

- Release solution build: zero warnings and errors (`final-build2.log`).
- Preview suite: 253 passed with process tests targeting the packaged host (`preview-packaged-final.trx`). Five new cases cover default application resources, host reuse and opt-out, libraries without App resources, Window-specific behavior and ancestor binding, and the distinction between absent preview data and a misspelled property on a real source. Two binding-origin probes now create the required hidden Window presentation surface.
- Shell suite: 531 passed (`shell-final.trx`), including source resource-setting invalidation and existing scenario behavior.
- Actual ColtonStack loaded-shell check: passed against the packaged hosts (`coltonstack-packaged-final.trx`).
- Portable publish: passed (`publish.log`).

Logs and failing/passing reproductions are under `artifacts/TestResults/coltonstack-preview`. Local screenshots and detailed observations are under `artifacts/external-preview`; these captures have not been published. Application resource changes still require a rebuild, and application data still requires a preview scenario or a supported explicitly supplied DataContext.

## Service registrations (2026-12-17)

**Code > Service registrations…**, also in the command palette, lists the solution's `IServiceCollection` registrations grouped by service, in the order they run, with the role of each (wins, also returned by `IEnumerable<T>`, not added by a `TryAdd`, removed by a later `Replace`), the constructor of the selected one as a tree of what supplies each parameter, what asks for the service, and a **Problems** tab: not registered, captive dependencies, circular constructors, registered twice the same way and possibly unused. The language worker reads it with Roslyn when the overlay opens and on **Refresh**.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: the overlay, the menu item, the palette entry and the keyboard behaviour of its lists were not seen.

- Workspace tests of this change pass: `DiRegistrationFormsTests`, `DiRegistrationOrderTests`, `DiRegistrationProblemsTests` and `DiRegistrationUsesTests`, 90 of 90. They build solutions in memory against a stand-in of `Microsoft.Extensions.DependencyInjection` compiled from source, and cover the `Add*`, `TryAdd*`, `TryAddEnumerable`, `Replace` and `RemoveAll` forms, keyed services and `AnyKey`, factories, instances, open generics, `AddHostedService`, `AddHttpClient`, `AddDbContext`, options and logging, helpers in other projects followed with their type arguments, two compositions, the uses (constructors, `GetService` and its family, generic calls, `typeof`), each problem kind, cancellation, and an older worker that does not know the request.
- A sabotage check made the missing-service and captive checks return nothing and a `TryAdd` always add: 13 of the then 84 failed, and passed again once restored.
- A review found three faults, each now covered by a test that failed before its fix (5 tests, all failing on the earlier code):
  - A constructor got every collection's registrations of an `IEnumerable<T>`, so a test container's scoped plugin made an app singleton "captive", and a test registration closed a false cycle. Now a constructor gets its own collection's registrations, exact before open generic; another collection's count only when its own has none. The constructor tree, captive and circular checks share these edges. Tested with an app and a test composition for captive and for circular.
  - With a host found, every `Microsoft.Extensions.*` and `Microsoft.AspNetCore*` type counted as registered, so a missing `AddMemoryCache` went unreported. Now only what a host is known to register counts. A generic host gives `IHost`, `IHostEnvironment`, `IHostApplicationLifetime`, `IHostLifetime`, `HostBuilderContext`, `IConfiguration` and `IMeterFactory`, plus logging, options and the container's own services. A web host adds `IWebHostEnvironment`, `IServer`, `IApplicationBuilderFactory`, `IHttpContextFactory`, `LinkGenerator`, `ObjectPoolProvider` and `DiagnosticListener`/`DiagnosticSource`. These lists come from the framework's behaviour as known, not from reading its sources here. `IMemoryCache`, `IDistributedCache`, `HybridCache`, `IHttpContextAccessor` and `IHttpClientFactory` count only with their `Add…` call; without it they are "not registered". Any other framework type under a host shows as "cannot tell", because the list cannot be complete. Those `Add…` calls are no longer rows that "cannot be followed".
  - Only files that mention "service" were read for registrations, so a partial class registering through a field declared in another file was missed. Now the other files are read too when they contain `.Add`, `.TryAdd`, `.Replace`, `.RemoveAll`, `.Insert`, `.Scan`, `Host`, `WebApplication`, `ConfigureWeb`, or the name of a helper method that takes a service collection. That lets through nearly every file that calls `.Add` on anything. What it still misses: a registration called without a dot (`using static`), and a helper whose collection parameter is named only through a global alias.
- CommunityToolkit's `Ioc.Default.ConfigureServices(...)` builds on the same `IServiceCollection`, so nothing special is needed for it; `Ioc.Default.GetService<T>()` and `GetRequiredService<T>()` count as uses, checked against the real CommunityToolkit.Mvvm assembly.
- Compiled only, not run: `WpfStudio.App` (0 warnings, 0 errors), `WpfStudio.Shell.Tests` with 13 new tests in `DiRegistrationsViewModelTests` and `DiRegistrationsShellTests` (the list and its groups, the filter and both dropdowns, the details tree with a missing parameter and a cycle, going to a row, a use and a problem's other end while the list is kept, refresh, the problems per kind with Possibly unused collapsed, an older worker's restart message, no solution, a superseded search, the copied list, and the palette entry).
- Checked by reading: every resource key, brush (in both themes), style, converter, icon name and binding path in the new overlay and the three lines added to `MainWindow.xaml` and `ShellTitleBar.xaml`; no TwoWay binding to a read-only property.

Not validated: any of it on Windows or in the window; a real solution with the real `Microsoft.Extensions.DependencyInjection` package (the tests use a stand-in with the same names and shapes); time on a large solution (nearly every file is read for registrations, four at a time, and at most 5,000 registrations and 20,000 uses are returned); Scrutor and other scanning, Autofac and other containers, and registrations made by reflection, which show as rows whose services cannot be known; the shell tests above.

## Multi-project preview dependencies (2026-09-29)

A new application → WPF control library → model library → NuGet package fixture reproduced three cold-source failures before the fix: an unknown custom XML namespace type, an unsuppressed referenced-control event handler, and a missing transitive package when previewing the control library's ordinary SDK output. A further test reproduced an assembly-qualified resource dictionary being resolved as a drive-rooted file path.

The preview now resolves referenced control types before preprocessing, discovers libraries that publish the requested XML namespaces, and fills missing output dependencies from the built runtime manifest and evaluated restore package folders. Runtime identifier selection excludes incompatible assets and compile references. Copies remain in the client-owned shadow directory. Source dictionary pack URIs are normalized without changing authored files. Dependency and manifest changes invalidate the host even when the main DLL is unchanged. Missing restored packages produce an actionable diagnostic and a later restore recovers on the next render. See [dependency loading and limits](docs/xaml-preview-dependencies.md).

The final Release solution build passed with zero warnings and errors. Verification on this workstation:

| Check | Result |
| --- | --- |
| Preview suite | 247 passed before the final restore-recovery case was added |
| Final dependency regression group | All 7 passed: cold CLR/XML namespace controls, transitive package, both dictionary URI forms, dependency rebuild without output locking, and missing-package recovery |
| Runtime suite | 21 passed initially, including all 5 dependency-catalog cases; the terminal-rendering case timed out during the parallel run and passed when rerun alone |
| Shell suite | 531 passed, including evaluated restore-path forwarding |
| Workspace suite | 607 passed, 1 SDK-specific case skipped; custom assets paths and worker transport covered |
| Portable publish | Passed with `-Configuration Release -SkipTests -SkipDebuggerDownload` after the tests |
| Exact packaged preview host | All 14 dependency and compiled-preview cases passed |
| Loaded designer UI | Passed against the packaged workspace and preview hosts |

Local build/test evidence is under `artifacts/TestResults/preview-dependencies/`, including the failing reproductions, `fix-build4.log`, full-suite TRX files, `dependencies-final.trx`, `terminal-retry.trx`, `packaged-preview.trx`, and `designer-ui.trx`. The multi-project fixtures establish these regressions; the user's specific failing solution has not yet been supplied. Native package selection is covered at the manifest level, not by a new native-DLL integration fixture. These checks do not expand runtime/architecture or physical-input acceptance.

## Compare any two files (2026-12-17)

**File > Compare with** (and the command palette) compares the active file with an open tab or any file, with the clipboard, or with its saved version while it has unsaved edits, and **Two files…** compares any pair. Comparisons use the existing `DiffView` and `TextDiff` unchanged, in an owned window per comparison (`Features/Compare/`). Reading, binary detection, the large-file question, encoding and line-ending labels and the "only line endings differ" verdict are in `src/WpfStudio.Core/Text/Compare/`.

Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`; no WPF code ran.

* `WpfStudio.Core.Tests` `CompareInputTests`: 19 passed on Linux (line-ending detection, drawn line endings, reading UTF-8 with and without a byte order mark and UTF-16, binary refusal, the 2 MB question and missing files, culture-independent sizes, the verdicts for line endings, final line break and encoding, labels). The two verdict tests were seen to fail with line-ending normalisation removed. Test files are written as explicit bytes.
* `WpfStudio.Shell.Tests` `CompareShellTests` (7 tests) only compile here; Windows CI is their first run. They cover each command's sides, labels and text, the saved-version command's enablement (notified once, not per keystroke), a refresh after buffer edits once typing pauses, a closed tab falling back to its file, a picked file starting in the active file's folder, open tabs offered before the picker, swapping sides, and a binary file refused with a message.
* `WpfStudio.App`, `WpfStudio.Core.Tests` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors.
* Checked by reading: every `StaticResource` and `DynamicResource` key in `CompareView.xaml` and the menu, the glyph names, and each binding path against `CompareSessionViewModel`.

Not validated (needs a Windows machine):

* The comparison window opening, its theme and title bar colours, Escape closing it, and that it closes with the main window.
* Each side's menu (built in code when its button is clicked) and the palette's "Compare with:" list ordering the open tabs before browsing.
* Refresh from a file changed on disk by another program (the open-document watcher is reused, not retested).
* The large-file question and the diff view's background comparison for files between 2 and 16 MB.

## Change review, diff view and Git workbench (2026-09-29)

The before/after review showed two plain text boxes in a fixed-width dialog, without syntax colouring or change markers, and its horizontal scroll bar sat directly under the text. It now fills the window with a list of changed files and their line counts, and a shared diff view:

* `TextDiff` (Core) is a Myers line diff with prefix/suffix trimming and a bounded edit distance. It pairs changed blocks into modified rows and marks the changed words inside them. Line-ending-only differences compare equal.
* `DiffView` (App) shows a syntax-highlighted side-by-side or inline diff. It uses AvalonEdit's C#, XML/XAML, JSON and SQL definitions. Unchanged regions collapse to three lines of context and expand on click, or **Whole file** shows everything. **F8**/**Shift+F8** and the overview ruler move between changes, and the view opens scrolled to the first one. Both columns scroll together, and their horizontal scroll bars are pinned to the bottom. Views narrower than 720 px switch to inline, and the toolbar compacts to fit. New and deleted files show a single column.
* The theme's multi-line `TextBox` now stretches its content host, so wrapped and scrolling text boxes keep the horizontal scroll bar at the bottom edge everywhere.

The Git pane was rebuilt around the same view:

* **Changes** lists staged and working files with status letters and hover stage/unstage actions. The selected file's diff loads immediately, against the index or HEAD, with the working-tree file or staged blob as the new side. Selection survives stage, unstage and refresh.
* **History** shows author avatars, branch and tag chips, relative dates, a filter, and paging beyond the first 50 commits. The selected commit shows its full message, author, parents and changed files with line counts, and a diff of each file against its first parent. Binary, oversized and submodule entries explain why no text is shown.
* The branch name in the header opens a switch/create picker. All diff reads use `--no-optional-locks`, so they never hold the index lock that a stage or commit needs.

The Release solution build passed with zero warnings and errors. The Release suites below ran on this workstation:

| Suite | Passed | Notes |
| --- | ---: | --- |
| Core | 231 | 13 added for `TextDiff`: identical/CRLF input, insertion alignment, word spans, dissimilar lines, unequal blocks, new/deleted files, hunks and context, bounded fallback, line splitting |
| Shell | 531 | 4 added: staged/working/new/deleted/binary versions, commit decorations/details/renames/root commits, `diff-tree` record parsing, and view-model paging, filtering, selection and restore after staging; the existing diff test now checks both versions |
| Preview | 241 | Unchanged |
| Native view | 61 | Unchanged |
| Loaded app UI | 1 | The change-preview step asserts the split diff and its added line; new captures `git-history*.png`, `git-workbench*.png` |

These checks do not establish physical pointer, wheel or keyboard acceptance of the new views.

## Move type to its own file, rename file to match type, and sync namespaces with folders (2026-12-17)

Three commands on the **Code** menu and in the command palette, each worked out by the language worker and shown in the change review before anything is written:

* **Move type to its own file** puts the type at the caret in `<TypeName>.cs` (`Result{T}.cs` when a non-generic `Result` takes the plain name), with its attributes, doc comment and leading comments, the file header, the namespace in its original form, only the usings it needs, the `#nullable`, `#define` and `#pragma warning disable` state that applied to it, a repeated `#if` condition (an `#else` or `#elif` branch becomes the negated or combined condition), and the `#region` lines that wrapped only the type. Line endings, byte order mark and indentation follow the old file; the new buffer takes the old file's encoding. The old file loses the type and the usings that became unnecessary; a partial type moves only the part at the caret. Nested types, code-behind classes, generated files, files with syntax errors, a type sharing a line with other code and a non-empty target file are refused with the reason in the status bar. Moving the only type of a file renames the file instead.
* **Rename file to match type** is offered when one top-level type, or exactly one public or internal type with helpers, is named differently from the file. `View.xaml.cs` code-behind and dotted file names are never offered. The review shows the file leaving and arriving, plus the project file when it lists the file; once accepted the file moves on disk and its tab follows.
* **Sync namespaces with folders…** opens a small overlay (built the first time it opens) with Scope (current file, current folder and its subfolders, current project, whole solution), the read-only rule "Root namespace of the project + folder path", **Update references in XAML** (on by default) and **Preview**. Folder names are made valid identifiers (`My Folder` → `My_Folder`, `1st` → `_1st`). Usings, fully qualified names, `global::` names, aliases, `using static`, global usings, crefs, extension methods, attributes, XAML `clr-namespace` prefixes and `x:Class` follow. Linked, generated, multi-namespace, namespace-less and non-provider-folder files (`<Folder NamespaceProvider="false">`) are skipped and counted in the review's notes; build output under `obj` (assembly info, global usings) is passed over without a note. A file whose move would collide with an existing type, make a name ambiguous or bind it elsewhere, leave a partial part behind, or split a XAML prefix across namespaces is left alone and named in the notes, never half-changed. A code-behind moves only together with its XAML's `x:Class`.

This work was written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the overlay, the menus, the palette, the change review or the shell commands.

| Check | Result |
| --- | --- |
| `WpfStudio.Workspace` and `WpfStudio.WorkspaceHost` build | 0 warnings, 0 errors |
| `WpfStudio.App` build | 0 warnings, 0 errors |
| `WpfStudio.Shell.Tests` build | 0 warnings, 0 errors |
| `WpfStudio.Workspace.Tests`, filter `TypeFile` | `Passed!  - Failed: 0, Passed: 115, Skipped: 0, Total: 115`: 51 `TypeFileMoverTests`, 36 `TypeFileNamespaceSyncTests`, 20 `TypeFileRenamerTests`, 8 `TypeFileXamlSyncTests` |
| `TypeFileShellTests` (11 cases) | Compile only; they need Windows. They cover when each command is enabled, review-before-write for move, rename and sync, the scope and XAML choices reaching the request, cancelling the form, and refusals in the status bar |

Four of the Linux tests failed before the code they cover was fixed (a doc comment before the type, a byte order mark, a qualified cref, and an `#else` branch), and removing the collision check makes `ATypeOfTheSameNameInTheNewNamespaceLeavesTheFileAlone` fail. Each workspace test that changes code also compiles the result and expects no errors.

Checked by reading: the overlay's `StaticResource` keys (`OverlayCard`, `IconButton`, `Caption`, `SectionLabel`, `AccentButton`, `Presence`) and MainWindow's `BooleanToVisibility` exist in `StudioTheme.xaml`; its `DynamicResource` brushes (`OverlayBrush`, `AccentBrush`, `DangerBrush`) are defined for both themes in `Palette.cs`; every binding names a member of `TypeFileSyncViewModel` or `ShellViewModel`; the `Folder` glyph exists. No converters were added.

Not validated:

* The shell tests, the overlay, the menu items and the palette entries on Windows.
* Real MSBuild projects with `RootNamespace`, linked items or `NamespaceProvider` folders through the worker; the planner was tested on in-memory solutions.
* Query-syntax LINQ that depends on a moved namespace's extension methods; usings inside `#if`; `XmlnsDefinition` URIs, which are not updated.
* Non-SDK projects, which need a `Compile` item for a moved type's new file; a rename updates such a project file, a move does not.
* Large solutions: time and memory of a whole-solution sync.
* A `{local:Foo}` markup extension where both `Foo` and `FooExtension` exist and only `Foo` moves: XAML would mean `FooExtension`, but the sync follows `Foo`.

## Designer canvas and live preview continuity (2026-09-28)

The XAML Designer was reorganized around its canvas: one toolbar, an icon outline that folds template parts, a fitted artboard sized from the root's `Width`/`Height` or `d:DesignWidth`/`d:DesignHeight`, zoom and pan controls, hover outlines, a labelled selection adorner, authored-element picking (**Ctrl+click** for template parts), editor selection mirroring, and property search with a set-values filter. See [working on the canvas](docs/xaml-preview-interaction.md#work-on-the-canvas).

Exercising the previous designer on the CounterApp sample reproduced four live-preview defects, now fixed:

* Every keystroke cleared the canvas, outline and properties for the 650 ms debounce plus the render. The last successful frame now stays visible, dimmed, until the new render lands; picking and inspection still require the current render.
* Unrenderable XAML left an empty canvas with the error only in the Diagnostics tab. A banner now shows the first error over the last frame, with **Go to error**.
* Each re-render dropped the selection. It is restored by unique `x:Name`, then authored position, then visual position, together with the selected property row, without moving the editor caret.
* A render superseded by newer typing terminated the preview process, so the next render cold-started a new one. The client now lets the healthy host finish in the background for up to three seconds, holding request order, and replaces only a host that is still busy.

The designer's TreeView item style also lacked `BasedOn`, which dropped the theme's full-row selection and chevrons; Live XAML had the same omission. Both now use the theme. The live-preview scenario list is no longer rebuilt on each render while its configuration is unchanged. The theme's `ActivityBar` starts its animation on `Loaded`, which throws for a bar that is collapsed before its template is built, so the designer creates its busy bar only while busy.

The Release solution build passed with zero warnings and errors. The Debug suites below ran on this workstation:

| Suite | Passed | Notes |
| --- | ---: | --- |
| Shell | 527 | 11 added: last frame, error banner and navigation, document switch, selection and property restore (named and unnamed), editor-mirroring echo guards, pick preference, outline folding, fit zoom, artboard presets, property search |
| Preview | 241 | 8 added: root/design-time artboard sizing and clamping, authored versus exact picking, superseded render keeps its host process |
| Native view | 61 | Unchanged surface gesture tests pass with hover and exact picking added |
| Loaded app UI | 1 | Extended: the broken-source step asserts the retained frame, visible error banner and restored `Greeting` selection against the real preview host |
| Runtime | 16 of 17 | `TerminalIntegrationTests.UnicodeAndControlCTravelThroughThePseudoconsole` times out in this automation session; it fails identically on unmodified `main` and does not involve the designer |

The [feature tour](docs/xaml-feature-tour.md#work-on-the-designer-canvas) adds two captures from this run and refreshes the designer and Live XAML captures. The portable package was not republished for this change. These automated checks do not establish physical pointer, wheel or keyboard acceptance of hover, zoom, panning or selection mirroring.

## Interactive rebase with a plan (2026-12-17)

**Tools > Rebase commits…** (also in the command palette) opens a form that plans `git rebase -i` with dropdowns and buttons: where to start (the upstream, the default branch, any branch, or the last N commits), an action per commit, moves, **Squash all fix-ups**, messages for rewords and squashes, and a preview of the branch afterwards. **Start** runs it after recording a backup ref; a stop for a conflict offers Resolve conflicts, Continue, Skip this commit and Abort; **Undo rebase** puts the branch back.

How it runs, decided after reading `Features/Git/GitService.cs` (which runs `git` with an argument list, `GIT_TERMINAL_PROMPT=0` and the editor `:`) and finding no process helper in Core that could be reused, so `Core/Git/RebasePlan/RebasePlanGit.cs` is a small one of the same kind:

- Every git command runs without a shell, with `--no-pager`, `GIT_TERMINAL_PROMPT=0`, `GCM_INTERACTIVE=Never`, `GIT_EDITOR=:` and `GIT_SEQUENCE_EDITOR=:`, its output captured as UTF-8, and is killed when cancelled. `GIT_DIR`, `GIT_WORK_TREE` and `GIT_INDEX_FILE` inherited from a parent are removed.
- The todo is written to a file in the temp folder and Git's sequence editor, for that one command only, is `cat "<file>" >` (set through `GIT_SEQUENCE_EDITOR`, which wins over `sequence.editor` and `core.editor`). Git runs it with the `sh` it ships and appends the path of its own todo. Backslashes, double quotes, dollar signs and backticks in the path are escaped, and on Windows its separators become `/`. `sh` and `cat` are part of Git for Windows; no other tool is used.
- A new message never goes through an editor: the runner first makes a copy of the commit with `git commit-tree <commit>^{tree} -p <commit>^ -F <message file>` and the original author's name, e-mail and date, which keeps the message byte for byte. A reword picks the copy; a squash is `pick` and `fixup` lines ending in `fixup -C <copy>`, which takes the copy's message as it is. This needs Git 2.32 or later.
- `rebase -i` gets `--no-autosquash --empty=drop`, `--autostash` or `--no-autostash`, `rebase.missingCommitsCheck=ignore` (the todo names copies in place of the originals), `commit.cleanup=verbatim` (picked messages keep their `#` lines whatever the repository sets), and a `core.commentChar` that no message of the todo starts a line with. **Continue** and **Skip** of a rebase this form started work out the same character again from the commands done and left, so when Git commits a resolved commit its own comment lines are removed and the message's `#` lines stay. A rebase started elsewhere continues with the repository's own setting, as the command line would.
- Signing (`commit.gpgSign`), hooks and the other settings are left as the repository has them. A commit Git applied but could not make (signing failed, a hook refused) is reported like a conflict, with Continue and Abort.
- Before the rebase starts, `git update-ref refs/wpfstudio/rebase-backup/<branch> <HEAD>`. Undo is `git reset --keep <backup>`, which refuses rather than overwrite uncommitted changes. Nothing pushes or deletes a ref.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`, Git 2.43.0), not on Windows. No WPF code ran: no window, menu, overlay or key binding was seen.

- `RebasePlanModelTests` and `RebasePlanRunnerTests` in `WpfStudio.Core.Tests`: 98 of 98 passed. The model cases cover grouping, every action and each check (merge commit, every commit dropped, squash or fixup with nothing before it, an empty message, uncommitted changes without the stash choice, a plan that changes nothing), the preview (rewritten and dropped counts, pushed commits, the commits each result is made of), the todo text, autosquash ordering, message text, the sequence editor's quoting, and parsing of `git log` and of the state files. The runner cases run real repositories in a folder named `repo with spaces é`, each with a local identity, `commit.gpgsign=false` and `core.autocrlf=false`, the branch named with `--initial-branch`: reorder, reword (quotes, several lines, `#` lines, `$` and backticks, non-ASCII, author and date kept), squash with the joined and with an edited message, fixup, drop, a mix, a root commit reworded, the repository's `core.editor`, `sequence.editor`, `rebase.autoSquash`, `rebase.missingCommitsCheck=error` and `commit.cleanup=strip` set, a conflict stop then continue after resolving (also inside a squash, and with a `#` line in the stopped commit's message), skip, abort back to the exact commit, the backup ref and undo, undo refused on another branch, the stash choice (restored, and kept in the stash when it conflicts), a merge commit refused, pushed commits found with a local bare remote, a target that already has one of the changes, a rebase in progress (also one started with plain `git rebase`) reported and blocking a new one, a signing failure reported as a stop, a plan for an old HEAD refused, and cancellation before and during the run.
- Seen failing without the code they test: with the comment character left out of Continue, `ContinueKeepsTheHashLinesOfTheStoppedCommit` and `AConflictInASquashContinuesWithTheWrittenMessage` failed (Git's own comment lines, or the message's `#` lines, were lost).
- `RebasePlanViewModelTests` (15 cases, a fake runner) is in `WpfStudio.Shell.Tests`, which only compiles here. The same 15 also ran and passed on Linux in a throwaway test project outside the repository that compiled the form's two view-model files with that test file; that project is not part of the change.
- Compiled, 0 warnings and 0 errors: `WpfStudio.Core`, `WpfStudio.Core.Tests`, `WpfStudio.App`, `WpfStudio.Shell.Tests`.
- Checked by reading: every resource key (`OverlayCard`, `IconButton`, `AccentButton`, `QuietButton`, `SectionLabel`, `Caption`, `CodeFont`, `BooleanToVisibility`, `Presence`, `Not`, the implicit `ComboBoxItem` style), every brush (`OverlayBrush`, `AccentBrush`, `DangerBrush`, `WarningBrush`, `MutedBrush`), every icon (`Commit`, `Close`, `Restart`, `Git`, `Continue`, `Refresh`, `ChevronUp`, `ChevronDown`, `Play`) and every binding path in `RebasePlanOverlay.xaml`, and the host in `MainWindow.xaml`, built only when the form first opens.

Not validated: any of it on Windows or in the window; `cat` through Git for Windows' `sh` with a temp folder whose path has spaces, non-ASCII letters or a short 8.3 name (the Core tests run on Windows CI and cover this); Alt+Up and Alt+Down while a dropdown or the message box has focus; signing with a real key, and hooks (the tests use no shell, so they set none); Git older than 2.32; a cancelled run that Git leaves with `index.lock` held; very long ranges (more than 500 commits are refused).

## Visual layout editing (2026-09-28)

Source previews now offer opt-in movement and eight-handle resizing for verified direct children of framework Canvas and Grid panels. Pointer gestures show draft bounds and snap guides; keyboard gestures support nudging and resizing. One completed gesture produces one reviewed source transaction and one workspace Undo. Canvas anchors and existing Grid tracks are preserved. The host checks source, parent, geometry and property provenance before review and again before applying. Unsupported or stale contexts explain why editing is unavailable.

The Release solution build passed with **zero warnings and errors** (`artifacts/TestResults/xaml-layout-editing/build-final.log`). All six affected suites then passed **1,046 checks**, with no failures or skips:

| Suite | Passed | Report in `artifacts/TestResults/xaml-layout-editing` |
| --- | ---: | --- |
| Core | 218 | `core-final.trx` |
| Shell | 516 | `shell-final.trx` |
| Preview | 233 | `preview-final.trx` |
| Native view | 61 | `nativeview-final.trx` |
| Runtime | 17 | `runtime-final.trx` |
| Loaded app UI | 1 | `app-final.trx` |

The 86 added cases cover layout calculation and atomic lexical edits (35), Shell review/undo/stale-context guards (8), host provenance plus real WPF rerendered geometry (26), and STA pointer/keyboard/capture/rendering behavior (17). Real rerenders check leading/trailing Canvas anchors, Grid alignments, Auto dimensions and opposite resize anchors. The extended loaded-app workflow verifies the visible draft, snapping, reviewed source change, unchanged disk file, rerendered bounds and exact Undo. The full workflow also passed its binding-error checks.

Initial test runs exposed desktop-pointer synchronization entering the synthetic adapter harness and an animation clock that had not begun ticking. The harness now excludes unrelated routed mouse moves while retaining real capture/lifecycle behavior, and the animation test seeks its controllable clock before asserting an active animation. The final suites retain all assertions. The capture-only follow-up wraps the fixture's Button attributes so the changed width is visible in the review; its build also passed with zero warnings/errors (`capture-build.log`).

The win-x64 package was refreshed (`publish-final.log`). The overlapping layout loaded-app workflow passed with `WPFSTUDIO_PREVIEW_HOST_UNDER_TEST` explicitly selecting its published host (`packaged-layout-ui.trx`), including both validation RPCs, source apply, rerender and Undo. The final packaging-only change repairs two existing notice links for the portable folder; the tested app and preview-host assembly hashes were unchanged by that republish. Fourteen project Markdown files match their source hashes, all fourteen capture/source/package image triples match, and 123 local links across the seventeen packaged Markdown files were verified. No new portable executable startup timing was collected.

The [feature tour](docs/xaml-feature-tour.md#move-and-resize-with-a-source-review) adds actual loaded-app captures of the draft and review. These automated captures and input-adapter checks do not establish physical-input acceptance. [Layout editing limits](docs/xaml-preview-interaction.md#move-and-resize-authored-elements) include reparenting, Grid track reassignment, toolbox insertion, templates, transformed/right-to-left frames and layout expressions. The [remaining roadmap](docs/xaml-devtools-design.md#full-goal-acceptance-ledger) still applies; this milestone does not establish Visual Studio parity or superiority.

## C# scratchpad (2026-12-17)

**Tools > C# scratchpad** creates, lists, renames and deletes single C# files in the data folder's `scratchpads` folder and runs the active one with `dotnet run file.cs` (Ctrl+Alt+F5). The output goes to the Output pane, the editor goes to the first error or to the line an exception came from, and Stop ends the whole process tree. Two commands add `#:project` and `#:package` lines.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: no window, menu, overlay or keyboard shortcut was seen.

- Core tests of this change pass, 141 of 141 (`ScratchpadStoreTests`, `ScratchpadDirectivesTests`, `ScratchpadOutputTests`, `ScratchpadProjectsTests`, `ScratchpadRunTests`). The run tests start real `dotnet run` processes: the SDK check, output on both streams and an exit code, the starting program with its `Dump` output and a build time, a compile error at its line in a file whose name has spaces and parentheses, the lines of an exception's frames, `Console.ReadLine` getting the end of input, Stop killing a program and the process it started, a `#:project` reference to a .NET library in a folder with a space, and `#:package Humanizer.Core@2.14.1`, which restored from nuget.org here (the test is skipped when nuget.org cannot be reached).
- Seen failing without the code: with the process tree left alive on Stop and without the line that ends a build, 2 of 2 tests failed (Stop timed out; no build time). With input left open, the input test hung until it was stopped.
- A scratchpad that references a WPF library builds here; it cannot start, because Linux has no Windows Desktop runtime. On Windows the same test checks the program's output.
- Compiled only, not run: `WpfStudio.App` (0 warnings, 0 errors), `WpfStudio.Shell.Tests` with 10 new tests in `ScratchpadShellTests` (new, list, rename and delete, Run only for a scratchpad and after saving, output and the first error, an exception's line, an SDK that is too old, Stop, the project reference on and off, and the versions offered by Add package). `WpfStudio.App.Tests` is not changed and was not built.
- Checked by reading: every resource key, converter, icon name and binding path in the new XAML, the menu and the key binding.

Not validated: any of it on Windows or in the window; how the Windows console encodes output (the starting program sets UTF-8, a file without that line may not); exit codes and stack traces as Windows prints them; package suggestions while typing an id, which run `dotnet package search` and could not reach the search service here; IntelliSense in a scratchpad, which is outside the solution; the shell tests above.

## Current-source XAML fields (2026-09-28)

Direct name, type, insertion and removal edits now update editor-derived C# page declarations from current evaluated XAML. The worker retains authored sources separately from its semantic solution, replaces only positively identified WPF page output, and leaves generated files unchanged on disk. Completion, diagnostics and C# F12 use current source; editor declarations do not establish runtime identity or replace compiling saved XAML. Reviewed name edits synchronize authored buffers and derived fields together without retaining compiler-baseline rename history.

Real-worker fixtures cover .NET 8–10, unbuilt evaluated pages, linked project contexts, independent discard, restart, malformed typing, authored collisions and custom control base changes. Shell cases verify refresh of unchanged C# editors and deterministic cancellation-after-commit notification recovery. The loaded-app workflow changes an unsaved named TextBox into a PasswordBox and observes the unchanged C# editor report CS1061 for `.Text`, then verifies direct rename completion and exact XAML navigation. The [feature tour](docs/xaml-feature-tour.md) includes the actual capture.

Review and regression runs caught and corrected shared synthetic paths across linked projects, an unsafe generated-document dereference, an accepted-text notification cache after cancelled mutations, and unnecessary semantic replacement on the first unchanged XAML synchronization. A smoke-test fixture now restores its unsaved buffers before opening the next workspace; its deliberate Cancel response had correctly prevented that transition. Existing stale-response assertions remain intact.

The final Release solution build passed with **zero warnings and errors** (`artifacts/TestResults/xaml-live-fields/build-final2.log`). The complete affected suites then passed **1,116 distinct checks**, with one opt-in SDK 8 check skipped and no failures:

| Suite | Passed | Result in `artifacts/TestResults/xaml-live-fields` |
| --- | ---: | --- |
| Workspace | 607 | `workspace-final2.trx` |
| Shell | 508 | `shell-final2.trx` |
| Loaded app UI | 1 | `ui-final2.trx` |

This includes 32 focused page-model cases, 13 new real-worker cases and six new Shell cases. Earlier focused reports overlap these totals. The isolated SDK 8 check was not rerun; the ordinary real-worker fixtures exercise .NET 8, 9 and 10 target metadata. All twelve documentation images were refreshed from the successful final loaded-app run and copied unchanged. These are automated app captures, not physical-input acceptance.

The win-x64 package was refreshed (`publish.log`). All **13 overlapping live-field integration cases passed** with `WPFSTUDIO_TEST_WORKSPACE_HOST` explicitly selecting the published worker (`packaged-live-fields.trx`). All 14 packaged Markdown files, 112 local documentation file links and twelve capture/source/package screenshot triples were verified. No new portable executable startup measurement was collected.

The current model's [coverage and limits](docs/xaml-named-elements.md#current-xaml-fields-while-editing) and the [remaining designer roadmap](docs/xaml-devtools-design.md#full-goal-acceptance-ledger) still apply. This increment adds no physical-input, clean-machine, typing-latency or Visual Studio comparison claims. Earlier performance reports remain tied to their recorded payload hashes.

## API load runs (2026-12-17)

Checked in a Linux container with the .NET SDK 10.0.405 and `EnableWindowsTargeting`; WPF did not run, so the overlay has not been seen on screen.

- `WpfStudio.Api`, `WpfStudio.Api.Tests`, `WpfStudio.App` and `WpfStudio.Shell.Tests` build with 0 warnings and 0 errors.
- 112 new test cases (87 tests) in `WpfStudio.Api.Tests` pass, run three times in a row: histogram percentiles against exact nearest-rank values (one sample, all equal, an even spread, a long tail, 50,000 random values) within half a percent, bucket bounds and the end buckets, fixed memory; the plan's 200-user, 10-minute and other limits, the ramp-up schedule, the load key; the verdict text for each limit, both together, 0 % errors and nothing completed; every failure kind from constructed exceptions; the recorder (totals, rows, cut-off requests kept out of the error rate, the per-second series and its bound, 20,000 records from parallel threads). Runs on a test clock with no sleeps: stopping after a time and cutting off the request in flight, live numbers of whole seconds only, ramp-up, pause, iterations, the 10-minute limit for iterations, timeouts (the request's own and the 30-second default), Stop. Runs against servers the tests start on the loopback interface: users sharing connections (counted on the server), every request in order with a row each, one request alone, status codes, a request's own tests deciding what fails, captures flowing to the next request of the same user, refused and reset connections, a TLS handshake answered in plain text, a silent server timing out on the run's clock, sending through a proxy, bodies counted and not kept. Refusals before anything is sent: no requests, a missing or expired OAuth 2.0 token, an address that cannot be built, a proxy that is not valid. History keeps 20 runs per workspace and compares with the right earlier run; Markdown and CSV output, with CSV cells starting `= + - @` written as text. With the clamp to the extremes, the user limit, the CSV prefix or the tests-decide rule taken out of the engine, 12 of these cases failed.
- Compiled, not run: six Shell tests in `ApiLoadViewModelTests.cs` (the dropdowns fill from a collection; Start disables the form and Stop ends the run; a finished run shows Passed and compares with the run before; a request that cannot be sent stops the run before it starts; closing stops a run; with no collection nothing can be sent).
- Read, not run: every binding path, command, style, converter and resource key in `ApiLoadOverlay.xaml` against `ApiLoadViewModel`, `ApiLoadDisplay`, `ApiLoadDisplayRow` and `StudioTheme.xaml` (`OverlayCard`, `Card`, `Caption`, `IconButton`, `AccentButton`, `Presence`, `BooleanToVisibility`; `OverlayBrush`, `BorderBrush`, `AccentBrush`, `WarningBrush`, `DangerBrush`, `SuccessBrush`, `MutedBrush`); the `Gauge`, `Close`, `Play`, `Stop`, `Copy` and `Export` icons; the overlay host in `MainWindow.xaml`.

Not validated: the overlay on screen in both themes, the chart's drawing, the twice-a-second refresh on the UI thread under 200 users, runs against real servers across a network, HTTP/2 and proxies other than a loopback one, certificate verification turned off, and the Shell tests themselves, which first run on Windows CI.

## Working XAML milestone for GitHub (2026-09-28)

This snapshot delivers the current authoring, isolated preview and opt-in live inspection workflows in the [feature tour](docs/xaml-feature-tour.md). The [remaining designer roadmap](docs/xaml-devtools-design.md#full-goal-acceptance-ledger) is future work rather than a prerequisite for this delivery. Earlier entries below record incremental development and retain the limitations that applied at each stage.

The complete Release solution build passed with **zero warnings and errors**. All nine test projects then ran sequentially with `-c Release --no-build --no-restore`: **1,773 passed, one opt-in check skipped, zero failures**.

| Suite | Passed | Skipped |
| --- | ---: | ---: |
| Core | 183 | 0 |
| Database | 41 | 0 |
| Runtime | 17 | 0 |
| Workspace | 562 | 1 |
| Shell | 502 | 0 |
| Preview | 207 | 0 |
| Inspection | 216 | 0 |
| Native preview controls | 44 | 0 |
| Loaded app UI | 1 | 0 |

Build and per-suite logs/TRX reports are under `artifacts/TestResults/release-snapshot/`. The skipped Workspace case requires the separately configured isolated SDK 8 toolchain; it was not rerun for this snapshot. The inspection suite exercises actual .NET 8–10 targets. The process-ownership script also passed all 26 assertions without launching or terminating processes.

The published worker passed all twelve overlapping name-projection integration cases in `artifacts/TestResults/xaml-devtools/name-projection-packaged-workspace.trx`. Production source has not changed since that package verification. The final loaded-app workflow refreshed all eleven actual application screenshots; the documentation and package contain byte-for-byte copies. Documentation links and packaged document/image hashes were checked again for this snapshot. Existing performance reports retain their original measured payload hashes; this pass adds no performance, clean-machine or physical-input claims.

## Extract XAML into a UserControl (2026-12-17)

**WPF > Extract to UserControl…** moves the element at the caret, or the one element a selection covers, into a new UserControl. A form takes the name and folder and lists what stops or endangers the extraction; the two new files and the edit to the view are reviewed and applied as one change.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: no window, menu, form or change review was seen.

- Workspace tests of this change pass, run natively: `XamlExtractTests` and `XamlExtractWorkerTests`, 133 of 133. They cover the element at the caret and an exact selection, refusals (property elements, design markup, resources, non-visual types), the stops (root, markup that does not parse, a name the code-behind uses with each use, an event handler with its method), the warnings (`ElementName`, `x:Reference` and `RelativeSource` across the boundary either way, `TemplateBinding`), resources copied nearest first with what they use, `d:DataContext` carried, the placement attributes left on the new tag, prefixes reused or added, re-indenting with tabs and spaces, CRLF kept, block and file-scoped namespaces, name and folder checks, and three runs of the real worker on projects on disk, one an old-style project whose file lists the new files.
- With the placement check, the handler stop and the resource collection taken out, 21 of these tests failed (`Failed!  - Failed:    21, Passed:   100`); with them back, all 121 pass.
- After review, 12 tests were added: placement bindings under a DataContext the element sets (it goes to the new tag when it reads the same there, else layout bindings stay inside and a bound attached property stops), and resource keys a use inside the part cannot reach (a sibling's, or one defined after the use) no longer hide the view's resource. On the code before these fixes 10 of them failed (`Failed!  - Failed:    10, Passed:   123`); the two that passed check behaviour that was already right.
- Compiled only, not run: `WpfStudio.App` and `WpfStudio.Shell.Tests` (0 warnings, 0 errors) with 8 new tests in `XamlExtractShellTests`: the form from a plan, the name check as it is typed, what will change, a stop that disables **Review changes**, a place link, a worker refusal kept in the form, and with the worker: the form on the element at the caret, one review with two new files and one edit, applying and one undo, a handler that stops, and outside XAML only the status bar.
- Checked by reading: every resource key, converter, glyph name and binding path in the new overlay and the menu, palette and window lines.

Not validated: any of it on Windows or in the window; the shell tests above; keyboard focus and Enter/Escape in the form; how the review shows two new files; Visual Studio building an old-style project after its file was changed; `Directory.Build.props` that turns default items off (only the project file itself is read); a folder with more than 20,000 files, where the folder list stops early; styles keyed by type, triggers and code that walks the visual tree, which are not checked.

## XAML DevTools: live compiler fields for reviewed names (2026-09-28)

Accepted page-name renames now synchronize authored buffers and generated-field changes together inside Roslyn. Requesting or cancelling the review leaves compiler state unchanged. Plans retain original compiler-checksummed XAML bytes, generated-document hashes and bounded rename steps; replay derives the generated text again rather than accepting replacement code. Current name metadata, field types/document identities and every linked owner are checked before committing. Generated output is never returned as an authored edit or written by projection.

The final Release solution build passed with zero warnings/errors (`name-projection-build3.log`). **1,065 distinct affected checks passed:**

| Suite | Passed | Results in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Workspace | 562 | `name-projection-workspace-full.trx` |
| Shell | 502 | `name-projection-shell-full.trx` plus `name-projection-navigation-final.trx` |
| Loaded app UI | 1 | `name-projection-ui-full.trx` |

The ordinary Workspace run retains one opt-in SDK 8 skip; the isolated SDK test was not rerun. The twelve new real-worker cases include .NET 8/9/10 fixtures, repeat rename of the same and another field, known-state undo, current C# completion/diagnostics/F12/references, linked contexts, worker restart before and after saving/closing, independent C#/XAML discard, closed C# refresh, cancelled/tampered requests, changed generated baselines, retired-name reuse by authored C#, changed namescope metadata and a cached replay with incoming C# field collisions. Rejected plans leave the prior authored versions valid. Three new Shell cases cover cancelled review, retaining the authored transaction after post-apply synchronization failure, and real rename/restart/undo with diagnostics refreshing in an unchanged C# editor.

The first focused run exposed legitimate WPF regeneration during workspace restart after saving XAML. Replay now adopts fresh output only after every current page field passes the ordinary checksum/type/name bridge in every owning project, and the loaded generated text matches disk. This retires the previous projection history; it does not replay an old generated overlay over the new compiler result. A Shell fixture initially captured generated bytes before MSBuild workspace loading could normalize its resource URI. Its comparison now begins after load; projection operations themselves preserve those bytes. Earlier failure reports remain local.

The full Shell run initially passed 501 cases. Its remaining navigation fixture attempted to reuse C# version 1 for different text after workspace Undo had now synchronized the original version. The fixture now edits the real editor buffer and synchronizes its incremented version, preserving all stale-action assertions. All three navigation cases passed on rerun; two overlap the earlier passes. The test-only build also passed cleanly (`name-projection-navigation-test-build.log`). Counts above deduplicate case-sensitive test IDs; focused runs overlap the full totals.

The complete loaded-app workflow passed, including new assertions that unsaved renamed C# has no compiler errors, completion includes the new field and omits the old one, C# F12 selects the exact current XAML declaration, and Undo restores healthy C# while generated bytes remain unchanged. All eleven [feature-tour captures](docs/xaml-feature-tour.md) were refreshed from that successful run and copied byte-for-byte. The rename review now explains the in-memory compiler update. These remain automated application captures, not physical-input acceptance.

The win-x64 package was refreshed (`name-projection-publish.log`). All **twelve overlapping projection integration cases passed** with `WPFSTUDIO_TEST_WORKSPACE_HOST` explicitly selecting the published worker (`name-projection-packaged-workspace.trx`). All 14 packaged Markdown files and eleven capture/source/package image triples matched their source hashes, and 101 local documentation links were verified. The existing performance summary also matches its packaged copy; its measurements still describe the earlier payload hashes recorded in that report. No new portable executable startup or performance measurement was collected.

This increment supports exact reviewed rename states, not arbitrary name/type edits or insertion/removal of named elements. Divergent unsaved XAML reports projection unavailable; a fresh compiler baseline retires old projection history, and undoing across that boundary can still require regeneration. History is limited to 32 steps, 32 generated documents per page and 32 projected pages, with per-model/workspace retained-text and aggregate proof-work budgets. The [named-element guide](docs/xaml-named-elements.md#live-compiler-fields-after-a-reviewed-rename) records lifecycle and limits. No new typing-latency, native-input, portable-startup or Visual Studio comparison measurements were collected; earlier performance reports retain their own payload hashes. The broader designer goal and GitHub delivery remain outstanding.

## Threads and stacks while debugging (2026-12-17)

**Debug > Threads and stacks…** (and the command palette) reads every thread of the paused program with its stack, says what each thread is doing, and shows them as a list (**Threads**) and merged by shared frames (**Stacks**), with a summary sentence for a blocked UI thread or a possible UI-thread deadlock.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: no window, menu, overlay, debug adapter or debugged program was seen.

- `WpfStudio.Core.Tests`, classes `DebugThreads*`: 136 of 136 pass. They cover every "what it is doing" rule with a stack that fits and a near miss (an idle UI thread waiting for messages is not blocked; a UI thread doing layout inside its loop is running; a pool thread whose own code is above `Task` frames is running; `TaskAwaiter.GetResult` and `Dispatcher.Invoke` count only with a wait above them; a program's own `Monitor` class is not a lock), thread kinds, frame names, the summary with and without a possible deadlock (never from one side alone, and never called proven), grouping, the filter, hiding threads without solution code, the merged tree (identical stacks, stacks parting at the bottom and at the top, one stack a prefix of another, one thread, none), folding of runtime frames, the plain-text report, and 200 threads of 100 frames analysed, merged, grouped and reported in under a second. With the idle-UI rule and the possible-deadlock condition broken on purpose, 6 of them failed.
- The 15 view model tests in `tests/WpfStudio.Shell.Tests/DebugThreadsViewModelTests.cs` that do not need the shell were also compiled into a throwaway net10.0 test project with the view model's own files, and passed there, 15 of 15 (with the "Running" handling removed on purpose, 3 failed; with the view opening the frame's source even when the debugger already did, 2 failed). The 16th test opens the real shell and only compiled. On Windows CI the whole class runs in `WpfStudio.Shell.Tests`.
- Compiled only, not run: `WpfStudio.Runtime` (the new `ReadAllThreadsAsync`), `WpfStudio.App` and `WpfStudio.Shell.Tests`, each with 0 warnings and 0 errors.
- Checked by reading: every resource key, converter, icon name and binding path of `DebugThreadsOverlay.xaml` and of the overlay host in `MainWindow.xaml`; that the host builds the overlay only when it opens.

Not validated: any of it on Windows or against netcoredbg. The frame names the rules read were written from .NET's and WPF's method names, not captured from netcoredbg, so a name it writes differently (for example without namespaces, or with `[External Code]` for whole stretches) may make a waiting thread read as running. The wait for the Debugger pane to show a thread's stack after a switch (up to 5 s) and the notice of each new stop (the debugger listing its threads again) were not seen working. A stack deeper than 100 frames hides the dispatcher loop at its bottom; the main thread then stands in for the UI thread in the summary.

Review fixes (same day): the summary said "this is a deadlock" when the UI thread waited synchronously while other threads waited for it, which the debugger cannot prove (the task or lock the UI thread waits on may finish without them); it now says "a possible deadlock, not proven", at the top of the view and in the copied report. Going to a frame the debugger already had selected (Enter on the current thread, or the same frame again after opening another document) only closed the view, because the debugger opens a frame's source only when its selection changes; the view now opens it itself in that case, through the shell's navigation to an execution line. Before the fixes, 5 of the 136 Core tests and 3 of the 15 view model tests failed; after them all pass. The navigation to the editor was not seen on Windows.

## XAML DevTools: named-element references and reviewed rename (2026-09-28)

Find References and reviewed Rename now connect a supported authored name declaration, its `ElementName` consumers and verified generated-field C# uses. Page and template identities remain separate even when their spelling matches. The bridge requires current compiler-generated WPF evidence: exact raw XAML checksum, mapped declaration line, root class and field type. Unsupported consumers, stale evidence, linked-context disagreement or new compiler conflicts block the complete rename. Generated edits exist only in the temporary compiler validation solution; the returned transaction changes authored source buffers.

The final Release solution build passed with zero warnings/errors (`name-refactor-build-final.log`). **1,050 distinct affected checks passed:**

| Suite | Passed | Results in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Workspace | 550 | `name-refactor-workspace-full.trx` |
| Shell | 499 | `name-refactor-shell-full.trx` |
| Loaded app UI | 1 | `name-refactor-ui-final.trx` |

The ordinary Workspace run retains one opt-in SDK 8 skip; the isolated-toolchain check was not rerun for this increment. The 75 added Workspace cases cover the checksum/generated-field bridge (30), real-worker refactoring (9), and authored occurrence/index validation (36). Real fixtures exercise .NET 8, 9 and 10 WPF metadata, linked pages, page/template duplicates, stale disk and buffer inputs, compiler conflicts and unsupported consumers. Two added Shell cases reject proposed edits to `.g.cs` and `.g.i.cs` without opening generated tabs or partially changing XAML. Focused reports (`name-refactor-focused.trx`, `name-refactor-shell-focused.trx`) overlap the full totals.

The loaded-app workflow verifies references from both languages, review/cancel, a two-file unsaved rename and one workspace Undo restoring both buffers. It checks that generated files are absent from results and edits. Inspection of the first successful run's capture exposed an existing Search label overlap; constraining the filename column fixed it, and the final complete UI workflow passed again. The [feature tour](docs/xaml-feature-tour.md) contains eleven actual loaded-app captures copied unchanged from the final run, including the three-location reference list and XAML/C# rename review. These are automated application captures, not physical-input acceptance.

The first build exposed one missing required resolver argument, which was corrected before testing. Separate real WPF probes confirmed the generated field's mapped attribute line, raw-byte checksum, root-name type and page/template distinction. A qualified `FrameworkElement.Name` attribute compiles without the ordinary generated field; the index now conservatively marks that unsupported name syntax instead of issuing a false missing-name warning. No application objects are constructed during language analysis.

The win-x64 package was refreshed (`name-refactor-publish.log`). All **nine overlapping name-refactoring integration cases passed** with `WPFSTUDIO_TEST_WORKSPACE_HOST` explicitly selecting the published worker (`name-refactor-packaged-workspace.trx`). The test-only build adding that host override also passed with zero warnings/errors (`name-refactor-test-build.log`). After the final documentation copy, all 14 packaged Markdown files and eleven image triples matched their source hashes, and 97 local documentation links were verified. The package includes the feature tour and named-element guide.

Live unsaved generated-field projection is still outstanding: after applying a page-name rename, save, build and reload to refresh C# field metadata. The review and [named-element guide](docs/xaml-named-elements.md#references-and-reviewed-rename) state this requirement. Broader name consumers and the [full designer acceptance ledger](docs/xaml-devtools-design.md#full-goal-acceptance-ledger) remain unfinished. No new native-input, typing-latency, portable-startup or Visual Studio comparison measurements were collected. Existing performance reports remain tied to their recorded earlier payload hashes. GitHub delivery remains pending completion of the broader work.

## Nest related files in Solution Explorer (2026-12-17)

Solution Explorer nests files by Visual Studio's rules (code-behind, Razor and Razor Pages code, source maps, Designer files, generated and T4 output, minified files, compiled style sheets, `appsettings.Development.json`-style variants), with `DependentUpon` from the project file first, in three modes: Off, As Visual Studio does (a new profile's default) and Also partial-class files. The choice is in the tree's context menu and the command palette; the toolbar button turns nesting off and on. The palette also gains **Solution Explorer: show the active document**.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: no window, tree, menu or palette was seen.

- Ran natively: `FileNestingRulesTests`, `FileNestingReplanTests` and `FileNestingLinksTests` in `WpfStudio.Core.Tests`, 103 of 103. They cover every rule with a match and a near miss, case differences, chains such as `a.b.c.json`, `DependentUpon` winning, pointing at a missing file or at the file itself, cycles that `DependentUpon` can close, partial files in each mode, 10,000 files in one folder (planned in well under a second; the bound is one second), reading `DependentUpon` from project files, and the saved mode. With the designer order swapped and `DependentUpon` ignored, 9 of them failed; with cycles left unbroken, 4 failed. A file added to a folder already shown nested is placed by planning the whole folder again and moving only the files whose parent changes; adding the files of seven folders one at a time, in every rotation of their order both ways, and taking them away again, gives the plan of the whole folder at every step with every file reachable. With the earlier placement by naming rules alone, 8 of these tests failed, among them a project file that puts `Shell.cs` under `Shell.Tools.Extra.cs` and an added `Shell.Tools.cs`, which left all three files nested under one another and out of the tree; with a cycle losing the link it was walked into first, as before, rather than the first by name, 3 failed, because the plan then depended on the order the files were listed in.
- Compiled only, not run: `WpfStudio.App`, `WpfStudio.Shell.Tests` and `WpfStudio.App.Tests`, each 0 warnings and 0 errors. The Shell tests added are 25: the tree in each mode, a parent that starts collapsed, switching modes with the expanded folders and the selection kept, the toolbar toggle, the saved mode applied once, revealing a nested file and clearing a filter that hides it, the filter showing a nested match under its parent, a file the model lists after a refresh, loose files, `DependentUpon` from a real project file, adding a code-behind file and a parent through the explorer, adding `Shell.Tools.cs` between two files the project file tied the other way, adding a file to a folder never expanded and under a collapsed parent, folders listed in the same order whether added through the explorer or built from the model, deleting, renaming and moving a XAML file with its code-behind, deleting `appsettings.json` with `appsettings.Development.json` left in the folder, and the palette listing the three modes and saving the one chosen.
- Both test assemblies set the explorer's default to nesting by name with partial-class files, the layout every test was written against before modes existed. A user's new profile gets As Visual Studio does; no test checks that default, because the test assemblies replace it.
- Building the tree of a project of 5,000 files in 50 folders, every folder and nested file expanded, measured with a throwaway console program that compiles the explorer's node code before and after the change (median of 31 builds, three runs, on a machine whose load average was near 30): before, nesting by name, 10 to 25 ms; after, the same nesting, 21 to 28 ms; after, As Visual Studio does, 13 to 15 ms; flat, 8 to 22 ms before and 19 to 22 ms after. The machine was too busy to tell differences of a few milliseconds apart.
- Checked by reading: the `x:Static` enum values, binding paths and icon name in the new context menu entries, and the palette entries' labels.

Not validated: any of it on Windows or in the window, including the context menu's check marks and double-clicking a parent (it opens the file and also expands or collapses it, as a folder does); the 25 Shell tests (the first Windows run failed three of them, one sorting with the wrong comparer and two reading a folder's children before expanding it; both were mistakes in the tests, now fixed, and the fixed tests have not run yet); reading `DependentUpon` from a large legacy project, which happens on the UI thread when a project is first expanded and again only after the project file changes; files changed on disk reaching the tree, which happens through the project model's refresh and a rebuild of the tree, not tested in the real shell.

## XAML DevTools: named-element authoring (2026-09-28)

The workspace worker now shares a compiler-backed namescope index across `ElementName` completion, hover, definitions, declaration diagnostics, spelling fixes and binding-path source inference. It recognizes `x:Name` and proven runtime-name aliases, including inherited metadata and the actual `x:Class` root type. Standard templates have separate local scopes. Unknown/custom/runtime scopes remain uncertain, and a missing authored page name is a warning because runtime registration or outer scopes may supply it. The [named-element guide](docs/xaml-named-elements.md) records syntax, limits and unsupported forms.

The final Release solution build passed with zero warnings/errors (`namescope-build5.log`). **973 distinct affected checks passed:**

| Suite | Passed | Results in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Workspace | 475 | `namescope-workspace-full.trx` plus `namescope-attached-final.trx` |
| Shell | 497 | `namescope-shell.trx` |
| Loaded app UI | 1 | `namescope-ui-final.trx` |

The ordinary Workspace run retains one opt-in SDK 8 skip; that optional isolated-toolchain test was not rerun for this increment. The new real-worker cases passed against actual .NET 8, 9 and 10 WPF reference metadata and built corrected fixtures. They cover completion, checked fixes, hover, F12, batch/open-buffer precedence, unsaved declaration changes and worker restart. The 107 focused cases (`namescope-focused3.trx`) overlap the full totals. Counts deduplicate by case-sensitive test ID.

Initial real-metadata tests exposed that WPF's standard `DependencyObject.NameScope` metadata identifies the normal namescope carrier; it does not make every element a custom scope. The index now distinguishes that exact framework metadata, including `NameScope` in WindowsBase, from genuine custom boundaries. One older synthetic attached-path fixture lacked resource/template metadata; after adding faithful stubs, all 42 cases passed without changing their assertions. They overlap 41 earlier passes and resolve the full Workspace run's single failure. Earlier failure reports remain local.

The loaded app workflow verifies the visible typo warning, name completion, an unsaved checked correction, hover, same-editor F12 and restoring the diagnostic after workspace Undo. Its first post-undo assertion raced the queued resource-snapshot invalidation. Draining the dispatcher before explicit analysis resolved the test race; the final full UI workflow passed with no binding errors. The [feature tour](docs/xaml-feature-tour.md) contains nine actual loaded-app captures copied byte-for-byte from that successful run. The added image shows the `XAMLNAME004` warning, not an autocomplete or quick-fix popup. These captures do not establish physical-input behavior.

The local win-x64 package was refreshed (`namescope-publish.log`). Three overlapping .NET 8–10 named-element integration cases passed with `WPFSTUDIO_TEST_WORKSPACE_HOST` explicitly selecting the packaged worker (`namescope-packaged-workspace.trx`). The package includes the named-element guide and all nine feature-tour images. Source, capture and packaged image hashes match; local documentation links and packaged document hashes were verified after the final documentation copy. No new portable startup timing was collected.

The existing sequential resource benchmark also passed all 456 observations at 20, 200 and 600 files with 30 iterations (`xaml-namescope-after-packaged.json`). Warm completion p95 was 12.62 / 7.27 / 7.32 ms; first completion took 484–532 ms after workspace load. The [performance report](docs/xaml-language-performance.md#named-element-integration-follow-up) and tracked summary retain all phases and the exact measured payload hashes, including the slower tails relative to the earlier package. This is a resource-workload regression check, not named-element scale, typing-latency or Visual Studio comparison evidence.

Named-element Find References, cross-language generated-field Rename, broader name-reference forms and the [full designer acceptance ledger](docs/xaml-devtools-design.md#full-goal-acceptance-ledger) remain unfinished. GitHub delivery remains pending completion of that broader work.

## Git worktrees (2026-12-17)

The Git pane's **Branches** tab ends with a **Worktrees** section: the list of worktrees with their branch, change count and marks, a form for a new worktree checked as it is filled in, and Open in new window, Open here, Copy path, Lock, Unlock, Remove… and Prune missing…. The command palette has **Git: worktrees**.

Checked in a Linux container (.NET SDK 10.0.405, `EnableWindowsTargeting=true`), not on Windows. No WPF code ran: the section, its form, its tooltips and the palette entry were not seen.

- `GitWorktreeTests` and `GitWorktreeRoundTripTests` in `WpfStudio.Core.Tests` pass, 100 of 100, with Git 2.43.0. The first cover the parser on hand-written output (with and without `-z`, Windows line endings, locked and prunable with and without a reason, C-style quoted reasons, bare and detached worktrees, paths with spaces, newlines and letters outside ASCII), the main, current and missing marks, what each action allows, the suggested folder and every folder and branch check, and the argument lists. The second run real Git in a temp folder: add for an existing local branch, a remote branch (its upstream is checked) and a new branch from a start point; add into an existing empty folder; a branch checked out in another worktree refused by the check as by Git; the list read the same with and without `-z`; lock with and without a reason and unlock; remove refused with changes and done with `--force`, and done without it when clean; prune after the folder was deleted, with the dry run first; and the worktree this window is in, found from `git rev-parse --show-toplevel`.
- Ten of them failed with the quoted-reason unquoting or the lock reason disabled in the parser, and passed again with it restored. A round trip found that Git names its record of a worktree after the folder with spaces replaced (`worktrees/deleted-wt`), which the prune test now allows for.
- Compiled only, not run: `WpfStudio.App` and `WpfStudio.Shell.Tests` (0 warnings, 0 errors), with 17 new tests in `GitWorktreesViewModelTests` against fakes of the Git calls, the Git pane and the shell: nothing read before the section is shown, the rows and their marks and counts, the branch choices and the name check, the folder following the branch until edited, the folder check, the arguments Create passes and the list read again after it, the reason every disabled action gives, Remove asking once for a clean worktree and twice (naming the count) before forcing, a failed command's message, lock and unlock, prune showing the dry run, Copy path, and another repository replacing the list.
- Checked by reading: every resource key, converter, icon name, brush and binding path in `GitWorktreesView.xaml` and the one host line in `GitBranchesView.xaml`.

Not validated: any of it on Windows or in the window; Git for Windows' own messages and the path forms it prints; the 8.3 short temp paths of the Windows runner; Open in new window really starting a second WpfStudio (and from a `dotnet`-hosted development run); Open here through the shell's workspace switch; the folder picker; the list in a pane floated into a window of its own, where the actions that need the shell are disabled; Git older than 2.36, whose `worktree list` has no `-z`: the fall-back to the newline form never ran, though that form itself was read from Git 2.43 in the round trip.

## XAML DevTools: shared binding explanations and cached path steps (2026-09-28)

Preview and Live XAML now share current binding observations, bounded validation rows, historical WPF evidence and a selected-expression explanation panel. The cached path adapter identifies the resolved prefix and first unresolved step without invoking model getters, converters or custom descriptor metadata. WPF can erase the failed owner's reference, so null intermediates and missing nested members remain distinct possibilities. Private field/type/enum shapes are guarded; unsupported or incomplete observations cannot establish recovery. Composite parent statuses and individual child observations remain separate.

The Release solution build passed with zero warnings/errors (`binding-path-build-final3.log`); the subsequent navigation-test-only build also passed cleanly (`binding-path-inspection-test-build.log`). **921 distinct affected tests passed**, with no unresolved failures or skips:

| Suite | Passed | Results in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Preview | 207 | `binding-path-preview-full.trx` |
| Inspection | 216 | `binding-path-inspection-full.trx` plus `binding-path-inspection-source-final.trx` |
| Shell | 497 | `binding-path-shell-final3.trx` |
| Loaded app UI | 1 | `binding-path-ui-final.trx` |

The Inspection run passed 213 cases initially. Three navigation assertions compared the newly enriched inspection record with a navigation response that intentionally contains only revalidated declaration/source data. Those assertions now exclude the diagnostic observation and explicitly require its absence from navigation responses. All five source-navigation cases passed on rerun, including the three corrected cases; two overlap the original 213. Counts above deduplicate by test ID, including case-sensitive theory inputs. Earlier failed reports remain available locally.

The 18 new Preview cases include guarded path/identity readers, two source/compiled host workflows, child-only Multi/Priority validation, and an invalid child outside the traversal limit. Live workflows exercise .NET Desktop 8.0.30, 9.0.20 and 10.0.11. Getter, converter, custom descriptor Name/GetValue, model write and opaque error-formatting counters verify passive observation. Edit conflict fingerprints now use weak cached path identities instead of the descriptor's virtual Name getter. Unsupported fingerprints cannot compare equal to authorize an edit. Existing temporary override/reset, source mapping and edit-lifetime cases passed.

The tests distinguish initial `Binding.DoNothing` from suppressing a later transfer, fallback from null replacement, current validation from historical notifications, and a composite parent's retained `UpdateTargetError` from recovered children and a successfully displayed target value. No parent status is rewritten as recovered. Source/compiled preview reinspection clears current errors on actual recovery while preserving historical evidence and exact expression IDs.

The 23 new Shell cases cover exact issue/child selection, unchanged property drafts, replacement rejection, old-host omissions and late replies across selection, pause, source and operation changes. An operation epoch suppresses stale binding explanations while retaining property/token updates needed by source-review conflict checks. Loaded UI validation exercises both real panels, exact navigation, visible cached steps, expanded details, scrolling and binding-error-free rendering. The [feature tour](docs/xaml-feature-tour.md) now contains eight actual loaded-app captures, copied unchanged from this final UI run; two show the shared path-step panels. These remain automated captures, not physical-input acceptance.

The local win-x64 package was refreshed (`binding-path-publish.log`). **18 overlapping packaged integration cases passed:** six source/compiled preview and declaration-navigation cases with `WPFSTUDIO_PREVIEW_HOST_UNDER_TEST` selecting the published host (`binding-path-packaged-preview.trx`), and 12 live diagnostic, declaration-navigation and binding override/reset cases with `WPFSTUDIO_INSPECTION_HOOK_UNDER_TEST` selecting the published hook (`binding-path-packaged-inspection.trx`). The live cases verify the loaded agent path. The package includes the new guide and all eight screenshots; source/capture/package image hashes match. Local documentation links and package document hashes were checked after copying this final validation record. No new portable executable startup timing was collected.

The [binding explanation guide](docs/xaml-binding-diagnostics.md) records supported observations and limitations. Continuous between-poll diagnosis, complete current null/conversion attribution, broader runtime compatibility and the [remaining full designer acceptance work](docs/xaml-devtools-design.md#full-goal-acceptance-ledger) are still outstanding. No new physical input or performance comparison was collected. The resource performance report below remains tied to its recorded earlier worker payload hashes.

## WPF refactorings under Ctrl+. (2026-12-17)

Five Roslyn refactorings for C# join the Ctrl+. list: convert an auto-property to a dependency property (read-only through a key when its setter is not public, optionally with a change callback), add the wrapper of a registered dependency property or Get/Set of an attached one, convert an auto-property to a notifying property (one, or every one of the class), convert one to a CommunityToolkit `[ObservableProperty]` field, and implement `INotifyPropertyChanged`.

Everything here was done in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting=true`. No WPF code ran, and nothing was seen in the editor.

- Ran: `WpfRefactoringDependencyPropertyTests`, `WpfRefactoringNotifyingPropertyTests` and `WpfRefactoringCatalogTests` in Workspace.Tests, 148 of 148 passed. They run over small in-memory projects and compare the exact resulting text, then compile it and require no errors. WPF and CommunityToolkit.Mvvm do not exist there: `DependencyObject`, `DependencyProperty`, `DependencyPropertyKey`, `PropertyMetadata`, `DependencyPropertyChangedEventArgs`, `ObservableObject` and the toolkit's attributes are stand-ins declared as source text in the test project, with the same names, namespaces and overloads as the real ones.
- They cover each refactoring and each case where it is not offered, next to one where it is; nullable annotations on and off; file-scoped and block namespaces, usings inside a namespace and a file with none; nested, generic and partial classes across two files; tabs, two and four spaces; CRLF and LF kept; comments, documentation and attributes kept; each of the three ways a class raises `PropertyChanged`, including a helper in a base class in another file; field names following the class.
- Through `CodeActionCatalog.GetAsync`: the dependency property actions and Implement INotifyPropertyChanged arrive with the built-in ones, and none of these is offered in a class that has nothing to do with WPF. With the registration line removed from `CodeActionCatalog.Load`, the two arrival tests failed.
- A caret in a method body, an expression-bodied member, a full property's accessor, a plain field or a constructor asks for no semantic model (counted through an internal hook), through the catalog and per provider; a caret on an auto-property does ask, so the count is real.
- Compiled only, with 0 warnings and 0 errors: `WpfStudio.App`, to show nothing else broke. No App code changed.

Not validated:

- Anything against the real WPF and CommunityToolkit.Mvvm assemblies, and the generated `[ObservableProperty]` property, which needs the toolkit's source generator.
- The actions in the editor on Windows: their order among Roslyn's, the preview and undo.
- Projects with an `.editorconfig` that asks for another indentation than the file has: added code follows the file, not the configuration.

## XAML DevTools: resource scalability and compiler metadata reuse (2026-09-28)

Ordinary XAML language requests now capture the current document/application dictionary dependency closure instead of reading every evaluated view. A separate bounded catalog retains all evaluated URI candidates, including unloaded duplicates. Physical reads are shared, while each logical import origin keeps its own relative base. Missing or ambiguous consulted inputs remain unknown. Batch analysis and rename keep their complete-scan requirements. Immutable per-snapshot resource fingerprints and weak compilation-keyed schema metadata eliminate repeated catalog hashing and assembly-attribute discovery without caching request overlays or cancellation.

The final Release solution build completed with zero warnings/errors (`resource-scale-cache-build.log`). **876 distinct affected tests passed:**

| Suite | Passed | Result in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Workspace | 400 | `resource-scale-workspace-full.trx` |
| Isolated SDK 8 compatibility | 1 | `resource-scale-sdk8-final.trx` |
| Shell | 474 | `resource-scale-shell-full.trx` |
| Loaded app UI | 1 | `resource-scale-ui-final.trx` |

The ordinary Workspace run's one opt-in skip passed separately under SDK 8.0.425. The 21 new Workspace cases comprise 14 index/discovery cases, three real-worker scale workflows, and four schema-cache cases. They cover unloaded duplicate identities, linked logical origins, inherited `xml:base`, bounded metadata and cancellation, unrelated versus consulted file locks, direct-key/reverse-merge precedence, unsaved dependency-only updates, same-length/same-timestamp disk changes, and retaining batch/rename refusal on incomplete scans. Metadata tests cover changed/generated/reference compilations and independent cancellation/concurrent callers. All 86 focused schema/resource checks passed in `resource-scale-cache-focused.trx`; they overlap the full-suite total.

The refreshed portable package passed **seven overlapping integration checks** with `WPFSTUDIO_TEST_WORKSPACE_HOST` explicitly selecting its `WorkspaceHost/WpfStudio.WorkspaceHost.dll` (`resource-scale-packaged-workspace.trx`). These include the three resource workflows, three scale workflows and qualified-binding regression. Final publication (`resource-scale-publish-final.log`) includes the documentation, benchmark summary and six unchanged feature-tour images with matching source hashes. Its measured worker payload hashes are unchanged.

The [performance report](docs/xaml-language-performance.md) compares identical sequential 20/200/600-file fixtures and 30 iterations using explicit prior/final packaged workers. The prior worker returned only incomplete resource results at 600 files. The final package returned **456 correct observations**: 366 RPC requests and 90 combined-cycle timings. Final warm completion p95 was **4.99 / 10.05 / 12.37 ms**; analysis p95 was **11.48 / 17.55 / 13.87 ms**. First completion still took **466–500 ms after workspace load**. At 600 files the incomplete prior answers are not a successful-result latency comparison. An initial closure-only implementation restored correctness but added repeated schema work; the final cache and package were measured separately after that finding.

Reports are `xaml-resource-scale-before.json`, `xaml-resource-scale-after.json` (intermediate), `xaml-resource-scale-cached.json` (final source output), and `xaml-resource-scale-after-packaged.json` under local `artifacts/performance`. [Tracked summary excerpts](docs/performance/xaml-resource-scale.json) contain machine details, correctness counts, all phase distributions, setup timings, report hashes and exact worker payload hashes. Tests and builds were stopped during measurements. The benchmark includes client serialization and transport but does not measure editor debounce, end-to-end typing latency, native input, concurrent workloads, arbitrary real-project scaling or Visual Studio performance. No new portable startup timing or physical-input validation was collected. Broader acceptance remains in [the full designer ledger](docs/xaml-devtools-design.md#full-goal-acceptance-ledger).

## Find XAML text to move to resources (2026-12-17)

**Code > Find XAML text to move to resources…** scans the active XAML file or a loaded project's XAML for text a person reads (display-property attributes, setters, element text, property-element text), suggests a resource name for each, and moves the ticked texts to a `.resx` with a public strongly typed class in one reviewed change: the entries, the regenerated class and `{x:Static}` in every XAML file.

**This entry was not produced on the Windows workstation the rest of this record describes.** The change was written and checked in a Linux container with no Windows machine and no Wine, with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran: not the application, the overlay or the Shell suite.

| Check | Result |
| --- | --- |
| `WpfStudio.App`, `WpfStudio.Core.Tests` and `WpfStudio.Shell.Tests` | 0 warnings, 0 errors |
| New Core cases (`XamlLocaliseScannerTests`, `XamlLocaliseKeysTests`, `XamlLocalisePlanTests`), natively on Linux | 181 of 181 passed: every display property and attached text property with a neighbour that is not one; markup extensions refused and `{}` text kept; empty, blank and wordless values, `d:` and `x:` attributes, design-time and `x:` elements and XAML that does not parse (listed with the parser's message); shortcut text, single characters and identifier-like values listed unticked; element text for each known element, unknown elements, headered elements' content, mixed content and comments listed but not movable; entities, CDATA, `xml:space="preserve"` (inherited and turned off again), tabs, CRLF; line, column and offset after multi-byte characters and a surrogate pair; build output folders; names from `x:Name` and property or from the text, unique against the target (case ignored) and within the batch, an existing name reused only for identical text, one name for identical text on and off; the checks on a typed name and their messages; each rewrite as exact text (attribute, attached property, single quotes, setter, element text for every known element, attributes on their own lines, property elements including `Setter.Value`, a `.Header` and an attached owner whose prefix the parent has; one that declares its own prefix left alone and listed as moved by hand), the namespace added, reused, kept clear of a taken prefix, with its assembly, on a self-closing root and beside a root's own rewritten attributes; CRLF kept; the rewritten file well formed; a second scan of it finding nothing to tick; the `.resx` text after adding entries. Breaking the offset shift past the new declaration and white-space collapsing on purpose made at least 40 of them fail. The rest of the Core suite was not run |
| New Shell cases (`XamlLocaliseViewModelTests`) | 15. Compiled, not run: names checked again against a `.resx` changed after the scan, on reopening and before moving, also when every ticked name reuses an entry; the scan of the active file with names, ticks, reasons and the summary; the target list, an internal class listed but refused and no `.resx` at all; typed names and their messages; a name the `.resx` holds used only for identical text; All, None and Suggested on filtered rows; Move showing one review of the `.resx`, the class and the view and changing nothing when declined; accepting it; the out-of-date notice and scanning again; results kept when reopened; one key for identical text off and on; going to a row |
| The new XAML (overlay, menu item, overlay host) | Read: every `StaticResource` key (`OverlayCard`, `IconButton`, `QuietButton`, `AccentButton`, `SectionLabel`, `Caption`, `CodeFont`, `BooleanToVisibility`, `Presence` and the implicit `ComboBoxItem` style) and `DynamicResource` brush exists, the icons exist, every binding path names a public member of `XamlLocaliseViewModel` or `XamlLocaliseRowViewModel`, and the two-way bindings (scope, target, filter, tick, name, the sharing box) go to settable properties |

Not validated, and to be checked on Windows before this is relied on: the overlay as drawn in both themes (the table's columns, a long list scrolling, a disabled target in the drop-down), the progress and Stop on a large project, double-click and Enter on a row while the name box or tick box has focus, the review and its tabs for a project with many files, the rewritten XAML loading in a real WPF build (element text turned into `Text`, `Content` and `Header` attributes, `x:Static` to a public class in the same and another assembly), and the Shell suite.

## XAML DevTools: project resource binding sources (2026-09-28)

Bindings can now use declared object types from evaluated external dictionaries and the owning application's resources. The same immutable resource context supplies completion, diagnostics, hover, definitions, spelling fixes, references and rename. Linked logical paths, nested relative imports and referenced-project component URIs retain their declaring XML namespaces and assembly identities. Unsaved dictionary changes invalidate consumers without changing their text. Current unsaved C# symbols remain authoritative.

The resolver checks direct keys before reverse-ordered merges. Missing or locked higher-priority inputs, runtime keys, unsupported providers, forward references, ambiguous types and uncertain scopes stay unknown. Imported structural types are checked against the actual framework symbols; matching type names alone are insufficient. Static aliases and supported Style.BasedOn declarations share bounded lookup and cycle guards. No application resource objects are constructed by semantic analysis.

Spelling fixes retain hashed/versioned prerequisites only for consulted resource files, including higher-priority dictionaries that had no matching key. A local design-context fix remains available when an unrelated dictionary is locked. Rename preserves complete scan guards and rebinds consumers against all proposed XAML texts. Shell tests cover open/closed prerequisite conflicts, no partial buffer edits, undo, stale replies, and releasing temporary dependency buffers without opening resource tabs. Disk checks are content comparisons before application, not continuous read leases; the existing external-file check-to-commit window remains.

The final Release solution build passed with zero warnings/errors (`resources-build-final2.log`). **855 distinct affected checks passed:**

| Suite | Passed | Result in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Workspace | 379 | `resources-workspace-full.trx` |
| Isolated SDK 8 compatibility | 1 | `resources-sdk8-final.trx` |
| Shell | 474 | `resources-shell-final.trx` |
| Loaded app UI | 1 | `resources-ui-final.trx` |

The ordinary Workspace run skipped the opt-in SDK 8 case; it passed separately under SDK 8.0.425. The 42 new Workspace checks comprise 38 semantic cases, three real-worker workflows and one evaluated metadata case. The 11 new Shell checks include real-worker editor lifecycle and dependency transaction cases. Those 11 were rerun successfully against the final worker (`resources-shell-focused-final2.trx`) after the framework-symbol identity change; they overlap the full Shell count. Initial focused reports also overlap these totals.

Real-worker tests change dictionary text without saving the consumer, close/discard overlays, update unsaved C# types, change same-length/same-timestamp files, lock/delete/recreate dictionaries, use linked resources in a referenced assembly, separate executable and library application scope, and retain rename prerequisites. Review caught and corrected invalid structural dictionary inference and skipped resource boundaries in BasedOn lookup. The initial build's duplicate primary-constructor capture warning was also removed.

The local win-x64 package was refreshed (`resources-publish.log`). Four overlapping real-worker integration checks passed with `WPFSTUDIO_TEST_WORKSPACE_HOST` explicitly selecting its `WorkspaceHost/WpfStudio.WorkspaceHost.dll`: the three resource workflows and the prior qualified-path regression (`resources-packaged-workspace.trx`). The package includes the feature tour and six images; source/package image hashes match. No new portable executable startup timing or physical-input validation was collected.

The [feature tour](docs/xaml-feature-tour.md) contains six actual automated loaded-app captures, copied unchanged into `docs/images/xaml/` for GitHub documentation. Captions distinguish observed UI from physical-input acceptance. README links and tour asset paths were checked. The new screenshots and tests do not establish physical input/IME/DPI behavior, large-workspace latency, arbitrary runtime resource attribution, or completion of the [full designer goal](docs/xaml-devtools-design.md#full-goal-acceptance-ledger).

## API client: HAR and Insomnia imports (2026-12-17)

The API client's import reads a HAR file (HAR 1.2, from a browser's network tab) and an Insomnia export (format 4, JSON) as collections. Credentials in either are imported as empty secret variables, never with their values. Written in a Linux container with .NET SDK 10.0.405 and `EnableWindowsTargeting`. No WPF code ran and the import command was not used in the window.

- 192 new tests in `WpfStudio.Api.Tests` ran natively and passed: `HarImportTests` (121), `InsomniaImportTests` (62) and `HarImportDetectionTests` (9). Every sample is written by hand in the tests; none is a capture of a real site. Credentials in the samples are made at run time, and the credential tests serialise the whole import result and its warnings and search them for each value.
- With the credential replacement switched off in the code, 19 of those tests failed (every credential header, query parameter and JSON property case, the warning, and the Insomnia header case); with it restored, all of them passed.
- A review found three faults, each now with tests that failed before the fix (7 failed, then all passed): credentials in a JSON body over 4 MiB were kept (bodies are now scrubbed in one streaming pass, at any size); requests that differed only in a kept header were dropped as duplicates (the kept headers are now part of what makes a repeat); and an Insomnia body type such as `text/yaml` was sent as the body kind's default (it is now kept as a `Content-Type` header unless one is typed).
- A HAR of 2,000 entries is read in full: the test checks the counts, not a time. The 100 MB refusal is checked with a stream that only reports its length, and nothing is read from it. A truncated file and malformed JSON give a `FormatException` that says what to do.
- The existing importers' samples (OpenAPI 3.1 YAML, Swagger 2.0, a Postman collection and environment, a WpfStudio export, a curl command) still import under their own format names.
- Built with 0 warnings and 0 errors: `WpfStudio.Api`, `WpfStudio.Api.Tests` and `WpfStudio.App`. The only App change is the import command's file filter, which now lists `*.har`, and its dialog title.
- Checked by reading: the import command reads the file as text, so the shared reader's 64 MB limit applies there before the HAR reader's own 100 MB one.

Not validated: importing a HAR saved by Chrome, Edge or Firefox, or an export written by a current Insomnia, on Windows; whether a browser records URL-encoded form fields encoded or decoded (they are decoded here); sending an imported request; the status line that lists the import's warnings in the window.

## XAML DevTools: native Tab handoff and focus scrolling (2026-09-28)

Boundary Tab traversal now moves focus synchronously through the editor's native container. Each attachment and call has a checked identity; repeated or opposite-direction calls no longer share a latest-only heartbeat slot. The editor verifies the actual child process/window, parent, current focus and temporary sender property before traversing. The preview pane participates in its parent's tab order as a local navigation group. Unknown callback outcomes end native interaction instead of replaying traversal.

The host samples supported focused-control bounds separately from heartbeats. Observations carry attachment, geometry sequence, focus epoch/time, native focus and DPI. The viewport scrolls minimally on both axes, reveals the nearest edge of a fully offscreen oversized control, preserves an already visible portion, and does not undo newer manual scrolling. Animated transforms are withheld before value evaluation; a real custom-animation test verifies that observation does not call its evaluator. Separate popup sources and unsupported geometry remain unavailable.

The independent watchdog also bounds an unfinished handoff while a nested application dispatcher loop continues answering heartbeats. A real two-process regression enters that loop during focus loss, verifies the handoff-specific three-second failure, confirms the exact child exits and checks that the editor dispatcher remains usable. Other regressions cover duplicate/stale grants, rapid suppression during attachment/update, same-session removal/reinsertion, geometry before attachment acknowledgement and manual-scroll freshness.

The Release solution build completed with zero warnings/errors (`native-handoff-final-build.log`). **697 distinct affected-suite tests passed, with no failures or skips:**

| Suite | Passed | Result in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Preview | 189 | `native-handoff-preview-final.trx` |
| Shell | 463 | `native-handoff-shell-final.trx` |
| Native controls/integration | 44 | `native-handoff-view-final.trx` |
| Loaded app UI | 1 | `native-handoff-ui-final.trx` |

The local `artifacts/WpfStudio` package was refreshed (`native-handoff-publish.log`). **22 overlapping packaged checks passed** with `WPFSTUDIO_PREVIEW_HOST_UNDER_TEST` explicitly selecting that package's `PreviewHost/WpfStudio.PreviewHost.exe`: 19 host/lifecycle/focus cases in `native-handoff-packaged-preview.trx` and three actual native-pane cases in `native-handoff-packaged-view.trx`. The latter include real Tab traversal, focus scrolling and nested-focus watchdog recovery. The package also contains the interaction guide and the proposed resource-resolution plan.

Initial runs exposed the pane's missing tab-order grouping and a test destination whose owner window could restore focus into its only child. Both were corrected without weakening the actual-focus assertions. A focus-geometry check timed out during concurrent native suite execution and then passed independently; its diagnostics now retain the last complete observation, and focus-sensitive checks run in the serialized WPF collection. The full Preview run passed with that isolation. Earlier failed reports remain under `artifacts/TestResults/xaml-devtools` for comparison.

These tests use actual WPF focus APIs, native callbacks and owned processes. They do not establish physical keyboard/pointer fidelity, IME, visible popup routing, mixed-monitor DPI, docking or accessibility. No new portable executable startup measurement or physical-input validation was collected in this increment. Cross-process native parenting still couples input queues; the independent watchdog remains necessary. The full designer goal remains open in [the acceptance ledger](docs/xaml-devtools-design.md#full-goal-acceptance-ledger). The new [resource-resolution plan](docs/xaml-resource-resolution-plan.md) is proposed language-engine work, not implemented coverage.

## XAML DevTools: qualified binding paths and preview focus (2026-09-28)

The language engine now resolves supported parenthesized and owner-qualified binding segments, including `(Grid.Row)`, `(local:Provider.Value).Name`, nested paths and collection continuations. It uses lexical namespace scope and readable compiler metadata without executing the project. Completion preserves owner prefixes and exact entity-encoded replacement spans; hover and definitions distinguish the owner, accessor and continuation. A real worker regression verifies that unsaved C# changes to the attached property's declared type immediately change XAML diagnostics, suggestions and definitions. Unknown registrations, dynamic sources and unsupported paths remain unresolved. Qualified tokens carry explicit incomplete rename/reference coverage.

Native preview keyboard entry now uses a separate revocable local focus grant and a typed result. Delayed responses cannot continue Tab navigation after the entry was superseded; delayed boundary notifications require focus still inside the current native viewport. Arrow navigation no longer requests Tab traversal. Tests cover local input/focus changes, expiry, session/suppression changes, newer requests in the same direction, revoked grants in the real host and successful no-tab-stop responses without stopping the process.

The Release solution build completed with zero warnings/errors (`qualified-bindings-final-build.log`). **1,009 distinct affected-suite tests passed:**

| Suite | Passed | Result in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Workspace | 337 | `qualified-bindings-workspace-final.trx` |
| Isolated SDK 8 | 1 | `qualified-bindings-sdk8-final.trx` |
| Preview | 184 | `focus-grants-preview-final.trx` |
| Shell | 463 | `qualified-bindings-shell.trx` |
| Native controls/integration | 23 | `focus-grants-view-final.trx` |
| Loaded app UI | 1 | `qualified-bindings-ui-final.trx` |

The regular Workspace run's one opt-in skip passed separately under the isolated SDK 8 host. The 43 new language checks also passed in `qualified-bindings-focused-final.trx`; focused reports overlap the full suites. The first focused run caught an owner-completion insertion that dropped its namespace prefix; the final result includes that correction and default/entity-encoded owner cases. A later test-only change allows the same worker regression to select the packaged worker explicitly.

The local `artifacts/WpfStudio` package was refreshed (`qualified-bindings-publish.log`). **17 overlapping packaged checks passed:** 15 native host/lifecycle cases, one actual native-pane integration and the new qualified-binding worker case. The runs explicitly selected `PreviewHost/WpfStudio.PreviewHost.exe` and `WorkspaceHost/WpfStudio.WorkspaceHost.dll` from that package. Reports are `qualified-bindings-packaged-preview.trx`, `qualified-bindings-packaged-view.trx` and `qualified-bindings-packaged-workspace.trx`.

These tests invoke WPF controls, input-pipeline events and real process protocols; they do not establish physical keyboard/pointer fidelity. The Windows interaction driver failed to initialize even after a reset, so no new physical-input validation or portable executable startup timing was collected in this increment. Rapid boundary-Tab notification ordering, scrolling keyboard-focused controls into view, popup keyboard routing, IME, mixed DPI, docking and accessibility remain acceptance work. Focus-grant checks also do not make a cross-process check-and-focus operation atomic. See [interaction limits](docs/xaml-preview-interaction.md) and [the full ledger](docs/xaml-devtools-design.md#full-goal-acceptance-ledger).

## XAML DevTools: native preview interaction (2026-09-28)

**Interact / Inspect** now embeds the existing preview presentation source in an editor-owned native container. Source and compiled Window/Page/UserControl tests retain the same native surface, managed view and edited property state across attachment, detachment and capture. The actual compiled Window remains an ancestor. Inspect preserves the selected node/property and unapplied draft; source changes revoke interaction even when automatic refresh is paused. Native content uses actual size and physical-pixel scrolling, while bitmap zoom and layout overlays remain in Inspect mode. See [behavior and limitations](docs/xaml-preview-interaction.md).

The client and host verify pipe-peer process IDs, per-launch session IDs, per-render surface IDs, container ownership/lease properties, command sequences and matching PerMonitorV2 contexts. An independent background heartbeat bypasses both ordinary request gates; its process test blocks an application property callback and proves that only the pinned preview process ends while another preview remains usable. Tests also cover concurrent Abort/Stop, detach/re-entry, same-process source replacement, stale callbacks and container destruction during pending attachment. EOF starts an unconditional background exit deadline covering blocked dispatchers and cleanup callbacks.

The final Release solution build passed with zero warnings/errors (`native-interaction-final-build.log`). **653 affected-suite tests passed, with zero failures or skips in the final runs:**

| Suite | Passed | Result in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Preview | 181 | `native-interaction-preview-final.trx` |
| Shell | 463 | `native-interaction-shell.trx` |
| Native controls and real-host integration | 8 | `native-interaction-view-final2.trx` |
| Loaded app UI | 1 | `native-interaction-ui-final.trx` |

The native integration test uses a real PreviewClient, bound DesignerViewModel and NativePreviewPane on an owned offscreen PerMonitorV2 dispatcher. It checks actual child process/window ownership, a temporary Text override, Inspect capture and draft preservation, same-process/window re-entry, overlay suppression/resumption and source invalidation. These STA tests live in a separate test assembly because the loaded-shell test shuts down WPF's process-wide Application object. The final loaded app screenshot is `artifacts/screenshots/xaml-preview-snapshot.png`.

The win-x64 portable package was refreshed with the interaction guide (`native-interaction-publish.log`). **18 checks against its explicitly selected PreviewHost passed**: 17 host/client cases (`native-interaction-packaged-preview.trx`) and the real native-pane integration (`native-interaction-packaged-view.trx`). These overlap the suites above. Coverage includes process-image verification, source/compiled capture, native attachment/detachment, popup cleanup, sequence/lease rejection, watchdog recovery and both EOF hang paths. The legacy direct-process test cleanup now also pins its process handle and terminates only that process.

The packaged executable smoke passed with **1,979 ms** start-to-idle shell, **136 ms** graceful shutdown, exit code 0, an isolated saved profile and no remaining owned children. Measurement: `artifacts/performance/xaml-native-interaction-portable-smoke.json`. This is a warm-workstation functional sample, not a clean-machine or cold-start benchmark.

Early runs exposed and repaired a missing shadow-directory setup in the direct-host test fixture, native-parent checks performed before restoring top-level window styles, teardown paths that bypass `HwndHost.DestroyWindowCore`, and a late failed attach discarding a newer session's queued work. The local bridge may remain hidden after Window.Close for WPF reuse; its remote lease is revoked immediately and explicit disposal destroys the HWND. A view without keyboard tab stops returns traversal to the editor without terminating its preview.

The tests establish native lifetime and observation behavior, not natural input fidelity. Physical pointer/keyboard use, IME, visible popup positioning/capture, mixed-monitor DPI transitions, docking/floating and accessibility remain acceptance gates. The prior native probe measured approximately three-second editor focus stalls before watchdog recovery; cross-process native parenting still couples input queues. The broader designer goal is not complete.

## XAML DevTools: state-preserving snapshots and preview lifetime (2026-09-28)

**Update snapshot** captures the existing preview and rereads its selected properties without recreating the view. Tests cover retained process/control/DataContext/binding identities, source and compiled scenarios, temporary override/reset state, actual tree mutations, repaired binding failures, stale versions, disposal during dispatcher settling, newer property selection/drafts and disappearing selections. A loaded TreeView reset regression guards against transient null selection erasing the property draft. The loaded app screenshot is `artifacts/screenshots/xaml-preview-snapshot.png`.

The new binding-history regression found a genuine listener bug: WPF's first binding initialization could replace `DataBindingSource` when tracing had not been enabled, silently discarding the registered listener. Preview now opts in once with `PresentationTraceSources.Refresh()` before registration and retains the exact source instance for disposal. Tests use actual WPF failure/recovery and a fresh isolated process, without a debugger or injected trace messages. Historical traces are labeled warnings; current failures remain errors with node/property identities.

Stop now revokes active and queued requests before waiting for the transport gate. Subsequent renders wait for completed cleanup and use a fresh cancellation epoch. Tests exercise signaled hung callbacks, concurrent stops, immediate restart, canceled Stop and independent/descendant process survival. Cleanup uses the launched process's pinned handle and never recursively kills by parent PID.

The Release solution build passed with zero warnings/errors (`preview-state-final-build.log`). **623 affected-suite tests passed, zero failures or skips:**

| Suite | Passed | Result in `artifacts/TestResults/xaml-devtools` |
| --- | ---: | --- |
| Preview | 169 | `preview-state-preview-final.trx` |
| Shell | 453 | `preview-capture-shell.trx` |
| Loaded app UI | 1 | `preview-state-ui-final.trx` |

The portable package was refreshed (`preview-state-publish.log`). Six tests against its explicit packaged PreviewHost passed (`preview-state-packaged.trx`), covering source capture traces, ordinary/scenario compiled capture, cancellation/restart ordering and the process-image-verified render/edit/reset path. The portable executable smoke passed with **2,740 ms** start-to-idle shell, **242 ms** graceful shutdown, exit code 0, saved isolated profile and no remaining owned child processes. Measurement: `artifacts/performance/xaml-preview-state-portable-smoke.json`. This is a warm-workstation functional sample, not a clean-machine or cold-start benchmark.

The separate `tools/InteractivePreviewProbe` build also passed with zero warnings/errors. Both offscreen modes exited 0: a native child HwndSource and a reparented actual WPF Window. They verified pipe/ HWND ownership, matching PerMonitorV2 contexts at 96 DPI, preserved Window ancestry in the Window case, owned popup cleanup, exact child termination and parent-dispatcher recovery. The final probes measured **3,124 ms / 3,077 ms focus stalls** before the background watchdog stopped the hung child. Posted characters and Tab changed state; posted mouse messages did not activate the button. These observations do not certify physical input, IME, visible popups, mixed DPI or docking. Native interaction remains experimental and is not exposed in the app. Results: `artifacts/performance/xaml-native-preview-probe.json`; detailed logs: `artifacts/probes/interactive-preview/child-final.jsonl` and `window-final.jsonl`.

## XAML DevTools: exact binding declaration navigation (2026-09-28)

**Show binding XAML** now selects the actual binding declaration in source preview and live inspection. The selector includes root and composite child expressions, and live binding issues require the same expression identity before navigating. Actual `BindingExpressionBase` and `ParentBindingBase` identities are weakly tracked; repeated paths, target source tags and same-path code replacements never substitute for declaration evidence. Shared style/resource binding objects retain their own origin. Template clones without WPF binding-object metadata remain unavailable.

Source preview now loads the retained transformed XML tree with original positions and base URI. Namespace normalization preserves attribute annotations, generated nodes receive an out-of-document position, and design-only/external origins are withheld. Live navigation verifies module/resource/PDB identity, captured build bytes, a stable file lease and exact editor text. Both workflows revalidate the actual expression after asynchronous source checks. Final buffer identity/version guards reject activation callbacks that edit, replace, close or redirect the target editor. Binding selection preserves the property draft, and truncated declaration trees have a visible coverage notice.

| Check | Result | Coverage |
| --- | --- | --- |
| Core full suite | 183 passed | 34 new exact-span cases: repeated same-line paths, inline/object/style/resource/composite forms, namespace aliases, entities, UTF-16 positions, multiline/CRLF text, malformed markup and nearby/invalid hints |
| Preview full suite | 157 passed | Retained-reader probes, real source and compiled hosts, qualified attached attributes, shared styles, composite child identities, generated/design/template origins, stale/replaced/removed targets and bounded capture |
| Inspection full suite | 216 passed | Actual binding origins on .NET 8/9/10, shared declaration versus expression identity, no extra getter reads in the measured fixture, forged/stale/replaced/unloaded requests, limits and exact transport acknowledgements |
| Shell full suite | 443 passed | Composite selection spans, initial/final revalidation, draft preservation, unchanged polling, issue identity, newer user selections, source/property/scenario/pause/disconnect changes, buffer activation guards and explicit unavailable coverage |
| Runtime full suite | 17 passed | Existing launch/debugger/runtime regressions |
| Full loaded-window UI | 1 passed | Actual preview/live selectors and commands, issue navigation, highlighted binding text, draft/source preservation, both themes and existing editor/designer workflows |
| Packaged preview host | 5 passed | Exact process-image assertion plus real source/compiled binding declarations against the published executable |
| Packaged inspection agent | 8 passed | .NET 8/9/10 declaration cases and payload/lifetime regressions with the explicitly selected published agent path |
| Portable executable | Passed | First idle shell 1,756 ms, graceful shutdown 225 ms, exit code 0, isolated profile saved and no owned children left |
| Smoke process ownership | 26 assertions passed | Reused parent/child PIDs, immediate-parent creation ordering, microsecond precision, missing identity, pinned handles and nonrecursive termination |

The distinct affected-suite total is **1,017 passed**, with no failures or skips in the final runs. Reports under `artifacts/TestResults/xaml-devtools` are `binding-source-core-final.trx`, `binding-source-preview-final2.trx`, `binding-source-inspection-final.trx`, `binding-source-shell-final2.trx`, `binding-source-runtime-final.trx` and `binding-source-ui-final.trx`. Focused/probe runs overlap these suites. The final Release solution build completed with zero warnings and errors (`binding-source-final-build.log`).

The loader probe exposed shifted positions in serialized preview markup and missing binding-origin metadata in instantiated templates. Review repaired generated-node position inheritance, quadratic origin traversal and a race where a delayed issue inspection could override a newer declaration selection. Enabling XAML debug information on the compiled preview test fixture required a targeted rebuild: WPF's incremental BAML cache retained its earlier metadata until regenerated. The final preview run covers that rebuilt fixture.

Package reports are `binding-source-packaged-preview.trx` and `binding-source-packaged-inspection.trx`; these overlap the suite tests. The portable smoke script's first run exposed an existing process-ownership bug: a reused parent PID caused a pre-existing Discord process to be misidentified and terminated by cleanup. Discord was reopened. The script now pins actual process handles, verifies creation-time ordering and exact CIM/handle identity at microsecond precision, rejects stale parent IDs, checks the HWND owner before close and never requests unverified process-tree termination.

The corrected smoke run passed; its workstation sample is `artifacts/performance/xaml-binding-source-portable-smoke.json`. Caches may be warm, and empty-shell timing does not measure designer interaction or large-project analysis. The side-effect-free ownership regression is `tools/Test-SmokeProcessOwnership.ps1`, with output in `binding-source-smoke-ownership.log`. The refreshed win-x64 package is `artifacts/WpfStudio`, including the binding-navigation guide and this validation record.

Screenshots `xaml-preview-binding-source.png`, `xaml-preview-binding-source-light.png`, `live-xaml-binding-source.png` and `live-xaml-binding-source-light.png` are under `artifacts/screenshots`. See [usage and remaining limits](docs/xaml-binding-navigation.md). Compiled-preview source verification, binding origins for template clones, classless dictionary mappings and winning resource/trigger attribution remain acceptance work; the broader XAML DevTools goal is not complete.

## XAML DevTools: property appearance and resource evidence (2026-09-28)

Preview and running-app inspection now share an **Appearance** tab. It shows the selected dependency property's effective value (complex values by type), current WPF precedence category and flags, relevant Style/BasedOn/template setter and trigger declarations, available resource-dictionary keys, current local DynamicResource keys, and matching historical StaticResource resolutions. Candidate declarations, current state and historical evidence are presented separately. Source positions remain unverified hints; this increment does not authorize new navigation or shared-style/resource edits.

The shared reader runs on the owning dispatcher with bounded traversal, declarations, dictionary sizes, text and capture work. It skips oversized dictionaries before copying keys, avoids dictionary/setter value evaluation and custom formatting/ambient/type-metadata callbacks, and records resource notifications with bounded weak associations. Reading the selected effective value still uses WPF's normal dependency-property system. Live reads require an opaque property identity observed on the current element/tree revision, including read-only and noneditable properties. Preview reads reject obsolete renders and nodes. Both panels reject late replies and preserve unapplied drafts; live pause/disconnect and source/scenario/selection changes clear stale details.

| Check | Result | Coverage |
| --- | --- | --- |
| Preview full suite | 147 passed | 12 new cases: real source/compiled hosts, Style/BasedOn/trigger declarations, merged/static/dynamic resources, deferred setter/resource constructors and custom formatting counters, stale renders, key limits, custom ambient/type callbacks and nested control-template targets |
| Inspection full suite | 192 passed | 14 new cases: actual .NET 8/9/10 applications on multiple dispatchers, read-only/complex identities, historical resources, deferred construction, forged/stale/unobserved/unloaded targets, weak cleanup, exact transport acknowledgements and older-agent/cancellation behavior |
| Shell full suite | 420 passed | 18 new cases: on-demand loading, draft preservation, current property metadata, late responses, source/scenario/session/pause/edit transitions, capability gating and separate current/candidate/history presentation |
| Runtime full suite | 17 passed | Existing launch/debugger/runtime regressions |
| Full loaded-window UI | 1 passed | Actual preview and live Appearance controls, rapid property selection during an outstanding read, source/draft preservation, resource history, both themes, selected-header visibility, property-row space and existing application workflows |
| Packaged preview host | 3 passed | Real process-image path assertions and source/compiled appearance cases against the published executable |
| Packaged inspection agent | 7 passed | .NET 8/9/10 appearance plus early diagnostics/collectible-agent lifetime and large-payload cases against the explicitly selected published agent |
| Packaged-host loaded-window UI | 1 passed | Appearance workflow with explicitly selected published preview/workspace hosts; overlaps the full UI case |
| Portable executable | Passed | First idle shell 2,165 ms, graceful shutdown 143 ms, exit code 0 and isolated profile saved |

The distinct affected-suite total is **777 passed**, with no failures or skips in the final runs. Reports under `artifacts/TestResults/xaml-devtools` are `appearance-preview-final.trx`, `appearance-inspection-final.trx`, `appearance-shell-final.trx`, `appearance-runtime-final.trx` and `appearance-ui-final.trx`. Package reports are `appearance-packaged-preview.trx`, `appearance-packaged-inspection.trx` and `appearance-packaged-ui.trx`; focused and earlier UI reports overlap these tests. The final Release solution build completed with zero warnings and errors.

Review repaired preview cancellation that could stop an otherwise current host, omitted outer-template setters on child controls, unbounded property metadata and virtual custom-Type access. UI validation caught a wrapped tab strip reducing property rows below the existing minimum; the final strip scrolls horizontally and reveals the selected header. The full UI run asserts at least 100 px for property rows and a fully visible selected Appearance header. Screenshots `xaml-preview-appearance.png`, `xaml-preview-appearance-light.png`, `xaml-preview-appearance-resources.png`, `live-xaml-appearance.png` and `live-xaml-appearance-light.png` are under `artifacts/screenshots`.

The refreshed win-x64 package is `artifacts/WpfStudio`, including [appearance usage and limits](docs/xaml-appearance.md). Startup measurements are in `artifacts/performance/xaml-appearance-portable-smoke.json`; caches may be warm and these timings do not establish large-project or typing-to-diagnostic latency. Complete resource lookup reconstruction, active/winning setter attribution, verified style/resource navigation and full framework/template coverage remain acceptance work. The language engine remains modular inside the existing workspace worker. The full product goal remains active in `docs/xaml-devtools-design.md`.

## XAML DevTools: preview scenarios, design values and type context (2026-09-28)

The designer now reads named scenarios from a project-local `wpfstudio.preview.json`. Explicit public static factories supply data in source or compiled mode and compose views with constructor dependencies in compiled mode. Selection requires Refresh; each scenario runs in a fresh isolated host. Accepted results identify the selected scenario and loaded build. Configuration fingerprints, editor revisions and linked-project identity changes invalidate stale previews and pending source edits. The engine remains in the existing modular workspace/preview processes; this increment does not introduce a separate language-server deployment.

Source preview applies supported design-time literals and property elements, including explicit data objects and collection samples, with a toggle and source-located unsupported-declaration diagnostics. Property metadata reports the actual WPF value source alongside an authored design baseline, allowing for application callbacks that subsequently replace the value. Design baselines cannot be written back as runtime XAML. The language service now uses the collection shape for `DesignInstance.CreateList`, resolves supported design DataContext object property elements, and excludes ignored design-only binding expressions from speculative runtime diagnostics and navigation. Declarative DesignInstance/DesignData objects are not yet instantiated by the preview.

| Check | Result | Coverage |
| --- | --- | --- |
| Core full suite | 149 passed | 22 new catalog cases: schema/field/name/path limits, linked paths, comments/BOM, cancellation, no assembly loading, reload/deletion and byte fingerprints despite unchanged timestamps |
| Preview full suite | 135 passed | 54 new scenario/design cases: actual factory execution, constructor services, resource identity, null data, inherited/local contexts, source maps, invalid/async/wrong-dispatcher factories, fresh processes, cancellation/timeouts, temporary edit/reset, design baselines, custom namespaces and the bundled CounterApp's three scenarios in both modes |
| Workspace full suite | 294 passed | 30 new design-context cases: collection/member/item completion and diagnostics, direct design DataContexts, source navigation, conflicting/unknown boundaries and ignored-content behavior |
| Isolated SDK 8 check | 1 passed | Actual SDK 8.0.425 WPF/Toolkit build and generated-member language service; the regular suite's opt-in skip is exercised separately |
| Shell full suite | 402 passed | 16 new scenario and context cases: explicit Refresh, configuration changes/reload, same-time fingerprints, late replies, provenance, linked-project/framework selection, immediate invalidation and pending source-review rejection |
| Full loaded-window UI | 1 passed | Actual scenario combo, design toggle and Refresh command; four rendered data states, compiled factory view, source preservation, both themes and existing application workflows |
| Focused final layout UI | 1 passed | Collapsed settings, header at most 120 px, property grid at least 100 px with visible rows, preview states and both themes; overlaps the full UI case |
| Published preview host | 54 passed + 1 UI passed | Explicit absolute packaged host path, with exact process-image assertions in CounterApp cases; overlaps the full suites |
| Portable executable | Passed | First idle shell 2,343 ms, graceful shutdown 186 ms, exit code 0 and isolated profile saved |

The distinct affected-suite total is **982 passed**, with no failures in the final runs. Reports under `artifacts/TestResults/xaml-devtools` are `scenarios-core-final.trx`, `scenarios-preview-repaired.trx`, `scenarios-workspace-final.trx`, `scenarios-sdk8-final.trx`, `scenarios-shell-repaired.trx` and `scenarios-ui-full.trx`. Final UI layout is covered by `scenarios-ui-layout.trx`; package checks are `scenarios-packaged-preview.trx` and `scenarios-packaged-ui.trx`. Focused/earlier reports overlap these results. The final Release solution build completed with zero warnings and errors. The later layout change was XAML-only and was verified in the focused source and packaged-host UI runs; other production code remained unchanged after its passing full suites.

Validation found and repaired a CLR namespace normalization defect: rewriting an `xmlns` assembly URI without rewriting element/qualified-attribute names broke custom source controls. It also found a design-only binding expression leaking an ancestor-type warning. Review added immediate preview shutdown when the linked editor changes owning project/framework, accurate inherited scenario attribution and Loaded-handler regressions for replaced design values. Test repairs normalized linked fixture paths, explicitly omitted CounterApp's nonexistent compiled App.xaml resource, and awaited the designer-opening command instead of starting a second unobserved refresh. Empty application resources still require an explicitly blank App resources setting; missing configured resources are not silently ignored.

Visual inspection found that always-expanded settings left too little space for property rows. The final pane keeps rendering/scenario controls and active state visible, moves detailed settings into a collapsed area and exposes full value-source tooltips. Screenshots `artifacts/screenshots/xaml-preview-scenarios.png`, `xaml-preview-scenarios-light.png`, `xaml-design-time-values.png` and `xaml-preview-factory.png` were inspected. The refreshed win-x64 package is `artifacts/WpfStudio`, including the sample catalog/factories and `docs/xaml-preview-scenarios.md`.

The published-host UI sample rendered four fresh-process scenarios in 1,005–1,218 ms each. Raw measurements are `artifacts/performance/xaml-preview-scenarios.json` and `xaml-scenarios-portable-smoke.json`. These workstation samples may use warm caches and do not establish large-project or typing-to-diagnostic latency. Preview remains .NET 10 on Windows; broader runtime/architecture fidelity, native input, complete resource/style attribution, declarative sample construction and Hot Reload remain acceptance work. The full product goal remains active in `docs/xaml-devtools-design.md`.

## XAML DevTools: formatting and structural typing (2026-09-28)

**Ctrl+Shift+F** now formats XAML as well as C#, preserves the editor selection and unsaved changes, and creates one workspace undo. The formatter edits source whitespace without serializing XML: quoted values, entities, comments, inline text and `xml:space` content stay intact. Compiler metadata supplies custom content-property and collection semantics. Typing assistance closes tags, pairs attribute quotes, completes closing tags and indents between matching tags, including completion punctuation replay and normal editor undo/redo. The final Release solution build completed with zero warnings and errors.

| Check | Result | Coverage |
| --- | --- | --- |
| Core full suite | 127 passed | Linear copying for large edit batches, stable same-offset edit ordering and invalid/overflowing edit rejection; existing transaction/source-edit workflows |
| Workspace full suite | 264 passed | 25 new formatting cases covering lexical preservation, content policies, compiler authority, actual custom WPF content metadata and unsaved changes, idempotence, budgets, unavailable contexts and failed worker loading |
| Isolated SDK 8 check | 1 passed | Actual SDK 8.0.425 WPF/Toolkit build and generated-member language service; the regular suite's opt-in skip is exercised separately |
| Shell full suite | 386 passed | 81 new formatting/typing cases: selection direction, shared undo, stale source/context/disk guards, unsaved C# metadata synchronization, C# formatting, encoded markup-extension characters and real AvalonEdit input/undo/redo |
| Full loaded-window UI | 1 passed | Bound Ctrl+Shift+F command, unchanged disk bytes, selection/undo, actual WPF object serialization before/after formatting, compiler-resolved custom content, both themes and existing application workflows |
| Published workspace worker | 1 passed | Focused editing UI with the absolute published worker selected and a custom content collection requiring project metadata; overlaps the full UI case |
| Portable executable | Passed | First idle shell 2,271 ms, graceful shutdown 135 ms, exit code 0 and isolated profile saved |

The distinct total is **779 passed**, with no failures in the final runs. Reports under `artifacts/TestResults/xaml-devtools` are `editing-core-final.trx`, `editing-workspace-repaired.trx`, `editing-shell-repaired.trx`, `editing-sdk8-final.trx` and `editing-ui-full.trx`. Earlier focused/full reports overlap these results. The last rebuild changed only the failed-load regression and test cleanup helper; production code was unchanged after the passing full UI and SDK 8 runs. `editing-packaged-ui-final.trx` explicitly selects `artifacts/WpfStudio/WorkspaceHost/WpfStudio.WorkspaceHost.dll` through `WPFSTUDIO_TEST_WORKSPACE_HOST`, verifies a connected worker process and formats a compiler-resolved custom collection.

Initial focused checks exposed an incomplete namespace-prefix exception and incorrect redo caret restoration; both were fixed, along with one incorrect expected quote offset in a test. Review added entity-aware markup-extension quote handling and closed a workspace-load interval in which incomplete ownership could look like standalone content. Formatting now waits for completed inventory and rejects unavailable explicit project contexts. A later full run exposed two fixture issues: an in-process regression attempted to load worker-only MSBuild assemblies, and immediate temp-directory cleanup raced worker termination. The regression now runs through the real worker; cleanup retries transient I/O failures for a bounded 3.15 seconds and still fails on persistent errors. Both repaired full suites passed.

The refreshed win-x64 package is `artifacts/WpfStudio`. Screenshots `artifacts/screenshots/xaml-formatting.png` and `xaml-formatting-light.png` were visually inspected. The published-worker UI sample took 39 ms for the small unowned buffer and 607 ms for the custom project content after workspace load. Raw data is `artifacts/performance/xaml-formatting.json`; startup data is `artifacts/performance/xaml-editing-portable-smoke.json`. These small workstation samples may use warm caches and do not establish large-solution or typing-to-diagnostic latency.

Standalone formatting uses conservative known-framework content rules. When known project metadata is unavailable, local fallback preserves content spacing, while unavailable/ambiguous owning contexts can withhold worker formatting. Unknown or opaque custom content, meaningful text, malformed XML and bounded-analysis failures remain conservative. Format-selection, linked tag-name editing, structural move/wrap commands and broader markup-extension coverage remain future work. This increment does not establish full Visual Studio parity; the broader product goal remains active in `docs/xaml-devtools-design.md`.

## XAML DevTools: references and rename across XAML and C# (2026-09-28)

**Shift+F12** now finds compiler-resolved binding-property and event-handler references in C# and evaluated XAML, including closed files. **F2** reviews the combined C#/XAML rename, preserves unsaved work and applies one workspace undo without saving. Queries work from either language, distinguish unrelated same-named members and carry checked source locations/project contexts. The Release solution build completed with zero warnings and errors.

| Check | Result | Coverage |
| --- | --- | --- |
| Workspace full suite | 239 passed | 46 new symbol extraction/integration cases: scoped property paths, exact/entity spans, selected event overloads, linked/referenced projects, interface/override families, source overlays, coverage bounds, compiler conflicts and implicit disk-refresh notifications |
| Isolated SDK 8 check | 1 passed | Actual SDK 8.0.425 WPF/Toolkit build and generated-member language service; the regular suite's opt-in skip is exercised separately |
| Shell full suite | 305 passed | 22 new reference/rename cases: preview/cancel/apply, shared undo, unsaved edits, version/hash/disk/read-only/context guards, closed-file cache release, linked navigation and immediate cross-editor semantic invalidation |
| Full loaded-window UI | 1 passed | Real references, three-file binding rename and two-file event rename, cancel/apply/undo, preserved unsaved text and disk bytes, immediate F12 and both themes, plus existing application workflows |
| Published workspace worker | 1 passed | Focused symbol UI workflow with the absolute published worker path selected; overlaps the full UI case |
| Portable executable | Passed | First idle shell 2,130 ms, graceful shutdown 134 ms, exit code 0 and isolated profile saved |

The distinct total is **546 passed**, with no failures in the final runs. Reports under `artifacts/TestResults/xaml-devtools` are `symbols-workspace-final.trx`, `symbols-sdk8-final.trx`, `symbols-shell-reviewed.trx` and `symbols-ui-final.trx`. `symbols-packaged-ui-final.trx` explicitly selects `artifacts/WpfStudio/WorkspaceHost/WpfStudio.WorkspaceHost.dll` through `WPFSTUDIO_TEST_WORKSPACE_HOST`. Earlier focused/full reports overlap these results. The last rebuild changed only the watcher test; production code was unchanged after its passing Workspace/UI runs.

The workspace integration theory renames both a binding property and an event handler, then builds actual WPF projects targeting .NET 8, 9 and 10. Review caught a semantic hazard beyond edited references: renaming a derived property could capture an untouched base-property binding. Rename now re-resolves every previously resolved occurrence, including untouched files, and rejects changed identity. A separate regression verifies that an internal closed-C# refresh notifies editors even when rename subsequently rejects a compiler conflict. The shell settles its explicit refresh before capturing the query context.

Initial checks repaired two assertions tied to Roslyn's edit chunking and one incorrect diagnostic ID in a new fixture. A full Shell run also exposed an existing file-watcher test race: duplicate notifications for one legitimate source edit arrived after the test cleared its queue. The corrected test retains event history and still rejects every generated-output, ordinary-output or reload notification. Its final full suite passed; production watcher behavior was unchanged.

The refreshed win-x64 package is `artifacts/WpfStudio`. Screenshots `artifacts/screenshots/xaml-symbol-references.png`, `xaml-symbol-rename-review.png` and `xaml-symbol-rename-review-light.png` were visually inspected. The packaged-worker sample took 1,247 ms to find references across C# and two XAML files after workspace load; raw data is `artifacts/performance/xaml-symbol-references.json`. Portable timing is `artifacts/performance/xaml-symbols-portable-smoke.json`. These small workstation samples may use warm caches and do not establish large-solution latency.

Rename covers verified binding property segments and event-handler values. Static design-type assumptions and unresolved runtime paths remain explicit coverage notes. XAML type/namescope refactoring, generated names, arbitrary markup extensions and reflection/string references require further work. Scan limits, malformed or unavailable source and conflicting linked meanings withhold rename. Every scanned XAML file remains a hashed prerequisite during review, even if it has no edits. The broader product goal remains active in `docs/xaml-devtools-design.md`.

## XAML DevTools: event-handler language assistance and generation (2026-09-28)

XAML event values now offer compatible C# instance methods, live missing/incompatible/ambiguous-handler errors, hover and overload-specific F12 navigation. **Create event handler** inserts a compiler-checked method into authored code-behind and fills an empty event value with an available name. The action preserves unsaved source, opens the method, refreshes the language service and uses one workspace undo without saving files. The final Release solution build completed with zero warnings and errors.

| Check | Result | Coverage |
| --- | --- | --- |
| Core full suite | 124 passed | No-op XAML prerequisites retain source/disk guards without becoming undo dependencies; existing transactions, newly created empty files and source-edit workflows |
| Workspace full suite | 193 passed | 37 event semantic cases and 16 generation cases, including overloads, keywords, accessibility, variance, generic inference, ref signatures, EventSetter, attached/routed events, incomplete C# types, budgets and existing language workflows |
| Isolated SDK 8 check | 1 passed | Actual SDK 8.0.425 WPF/Toolkit generation and language service; this opt-in case is skipped in the regular suite and exercised separately |
| Shell full suite | 283 passed | 14 cross-file event-action cases plus existing designer/inspection workflows; version/hash/disk/read-only/selection/context guards, code-behind activation, immediate F12 and shared undo |
| Full loaded-window UI | 1 passed | Existing application workflows plus handler completion, hover/F12, actual bound quick-fix menu execution, diagnostics recovery, unchanged disk bytes and undo; both themes |
| Published workspace worker | 1 passed | Focused event UI workflow with the absolute published worker path explicitly selected; overlaps the UI case |
| Portable executable | Passed | First idle shell 2,041 ms, graceful shutdown 142 ms, exit code 0 and isolated profile saved |

The distinct full-suite total, including the separately exercised SDK 8 case, is **602 passed**, with no failures. Reports under `artifacts/TestResults/xaml-devtools` are `events-core-final.trx`, `events-workspace-reviewed.trx`, `events-sdk8-final.trx`, `events-shell-final.trx` and `events-ui-full.trx`. Earlier focused runs overlap these suites. The final `events-ui-reviewed.trx` rerun covers the last naming correction and improved screenshot timing; the Core/Shell implementation was unchanged after its full passing runs. `events-packaged-ui-final.trx` uses `WPFSTUDIO_TEST_WORKSPACE_HOST` pointing explicitly at `artifacts/WpfStudio/WorkspaceHost/WpfStudio.WorkspaceHost.dll`.

The real worker generation theory builds actual WPF projects targeting .NET 8, 9 and 10 twice each: named-handler creation shared by ordinary, owner-qualified routed, attached and EventSetter wiring, then empty-handler naming with fields introduced by unsaved XAML. It verifies namespaced/entity-encoded `x:Name`, unqualified `Name`, ignored design names, unsaved C# preservation, version/hash prerequisites and collision rejection. These target builds use the normal installed SDK; the separate isolated SDK 8 check verifies the older SDK itself.

Initial focused runs caught incorrect identifier validation and a synthetic compiler-probe statement error; both were repaired before the passing runs. Final review also caught a possible collision with fields introduced by unsaved XAML. Generation now reserves current authored names before choosing or accepting a method name. Names from nested scopes are conservatively reserved too. The UI fixture awaits the actual bound asynchronous command and reacquires current menu actions after selection/semantic refreshes.

The refreshed win-x64 package is `artifacts/WpfStudio`. Screenshots `artifacts/screenshots/xaml-event-diagnostics.png`, `xaml-event-actions.png`, `xaml-event-generated.png` and `xaml-event-generated-light.png` were visually inspected. The published-worker completion sample was 73 ms after workspace load and initial analysis; raw data is in `artifacts/performance/xaml-event-completion.json`. Portable timing is in `artifacts/performance/xaml-events-portable-smoke.json`. These are small workstation samples with potentially warm caches, not cold-start or large-workspace latency guarantees.

Generation requires an identifiable existing writable C# partial-class source file. Generated/ambiguous/linked destinations, existing conflicting members and unsupported signatures withhold the action. Missing or malformed C# declaration/type information remains unverified instead of producing a guessed incompatible-handler error. Analysis bounds authored events and compiler probes separately. Inline `x:Code`, `x:Subclass`, broader language/event forms and file-local extension-method behavior need further support. This increment does not establish full Visual Studio parity; the broader goal remains active in `docs/xaml-devtools-design.md`.

## XAML DevTools: shared layout inspection and overlays (2026-09-28)

The XAML Designer and Live XAML panes now share a **Layout** tab with cached desired/render/actual sizes, parent layout slot, dimensions, margins, alignment, padding/border values, transforms, visibility, DPI and clipping observations. A shared .NET 8 WPF diagnostics library supplies both the isolated preview and live .NET 8–10 agent. Toggleable overlays distinguish the slot, render box, supported margin outline and approximate cached clip bounds. The final Release solution build completed with zero warnings and errors.

| Check | Result | Coverage |
| --- | --- | --- |
| Preview full suite | 81 passed | Passive capture, distinct coordinate frames, RTL/transforms, padding/borders, cached clips, pending/hidden/collapsed layout, bounded unsupported cases, no virtual layout-clip/custom CLR getter invocation, strict finite JSON, real host RPC and existing preview/edit workflows |
| Inspection full suite | 178 passed | Actual adorner polygon coordinates across .NET 8/9/10, separate UI dispatchers and popups; normal-highlight compatibility, removal, picking, detach and abrupt EOF cleanup; forced-GC/lazy-library lifetime regression and existing runtime inspection/edit workflows |
| Shell full suite | 269 passed | Layout capabilities/toggles, late successful/failed replies, selection/source/session invalidation, unavailable state, pause/resume cleanup with auto-refresh off and existing language/designer/live workflows |
| Full loaded-window UI | 1 passed | Actual Layout tabs and overlay checkboxes, preview render-pixel changes, live layout facts, both themes and existing project diagnostics/source-edit workflows |
| Explicit published hosts | 8 passed | One preview RPC case and seven live layout/lifetime cases using absolute published executable/startup-hook paths; these overlap the full suites |
| Portable executable | Passed | First idle shell 2,195 ms, graceful shutdown 145 ms, exit code 0 and isolated profile saved |

The distinct full-suite total is **529 passed**, with no failures or skips. Reports under `artifacts/TestResults/xaml-devtools` are `layout-preview-first.trx`, `layout-shell-first.trx`, `layout-inspection-final.trx` and `layout-ui-final.trx`. The preview and Shell sources were unchanged after their passing runs. `layout-inspection-focused.trx` and `layout-packaged-inspection.trx` each contain the same seven focused cases; `layout-packaged-preview.trx` contains the single preview case. The earlier UI pass overlaps the final UI run.

The first runtime run exposed two repaired issues. The geometry-observation fixture assumed flattened paths always had a non-null transform; it now handles the identity case. Large property payloads also exposed premature finalization of the agent's collectible load context before the new diagnostics library was loaded. Startup transfers strong context ownership to the asynchronous session, which retains it through cleanup and then explicitly unloads it. The existing .NET 8/9/10 payload theory now forces target-side GC before first inspection, verifies the diagnostics assembly is still cold and no unload has started, verifies lazy inspection succeeds, and observes a single unload notification after disconnect. This confirms initiation of unloading, not complete collection of every framework cache.

The refreshed win-x64 package is `artifacts/WpfStudio`. Published-host tests explicitly check the launched preview executable and loaded agent paths and exercise the new shared library through real RPC. Raw startup measurements are in `artifacts/performance/xaml-layout-portable-smoke.json`; these are workstation samples with potentially warm caches, not cold-start or large-application latency guarantees. Screenshots `artifacts/screenshots/xaml-designer-layout-details.png`, `xaml-designer-layout-details-light.png`, `live-xaml-layout.png` and `live-xaml-layout-light.png` were visually inspected.

Facts and outlines are last-observed snapshots; refresh after layout changes. Capture never forces measure/arrange. It withholds unsupported, pending, collapsed or detached geometry and bounds ancestor/transform/clip traversal. Clip outlines approximate bounds; original measure constraints, complete clip/effect/occlusion regions and continuous layout-event tracing remain unavailable. Live outlines require an adorner layer. These checks do not establish full native-input/DPI fidelity or superiority to Visual Studio; the broader goal remains active in `docs/xaml-devtools-design.md`.

## XAML DevTools: project-wide language diagnostics (2026-09-28)

Evaluated project XAML is now checked in the background even when its files are closed. Linked files receive separate results for each owning project; the editor's Project selector controls completion, diagnostics, hover, definitions and fixes. Closed C# changes refresh the Roslyn solution, while open unsaved buffers retain precedence. The Release solution build completed with zero warnings and errors.

| Check | Result | Coverage |
| --- | --- | --- |
| Workspace full suite | 140 passed | Closed/linked XAML contexts, open overlays, closed C# refresh, referenced-project uncertainty, missing/locked source recovery, budgets/cancellation, bounded diagnostic construction and existing language/compiler workflows |
| Isolated SDK 8 check | 1 passed | Actual SDK 8.0.425 WPF/Toolkit build, generated members, diagnostics and completion through the .NET 10 worker; this check is opt-in and skipped in the regular suite |
| Shell full suite | 260 passed | Serial/debounced scans, stale results, linked/configuration/directory watchers, bounded diagnostic navigation, explicit project context, stale completion/fix rejection, healthy-project availability beside locked model sources, build-diagnostic preservation and existing designer/inspection workflows |
| Full loaded-window UI | 1 passed | Closed linked-file issue discovery, exact project selection on navigation, actual Project ComboBox, automatic diagnostics recovery after a closed model edit, both themes and existing designer/live-source-edit workflows |
| Packaged workspace worker | 1 passed | The focused project-analysis UI workflow with the absolute published worker path selected explicitly; overlaps the full UI case |
| Portable executable | Passed | First idle shell 2,693 ms, graceful shutdown 158 ms, exit code 0 and isolated profile saved |

The distinct total is **402 passed**, with no failures; the regular suite's one opt-in skip was exercised separately. Reports under `artifacts/TestResults/xaml-devtools` are `project-xaml-workspace-final.trx`, `project-xaml-sdk8-final.trx`, `project-xaml-shell-review-recovered.trx` and `project-xaml-ui-final.trx`. The later focused UI rerun, `project-xaml-ui-review-recovered.trx`, also passed after the availability correction; it overlaps the full UI case. Earlier focused runs overlap these suites. Initial Shell failures were Windows path-separator mismatches in fixture expectations; normalized expectations passed the final full run. The actual loaded UI screenshot is `artifacts/screenshots/xaml-project-diagnostics.png` and was visually inspected.

Final review found and corrected an availability issue: a locked model in one project could keep every editor in a global pending state even after disk reconciliation finished. A real two-project regression now confirms a watched change restores the healthy project's new completion member while the locked project's batch and on-demand analysis remain unavailable. One subsequent parallel MSBuild node exited unexpectedly; the final solution build with two nodes passed without warnings or errors. Interrupted test runs with missing/unreadable reports were not counted; their replacement runs are the `review-recovered` reports above.

The refreshed win-x64 package is under `artifacts/WpfStudio`. `project-xaml-packaged-ui-final.trx` sets `WPFSTUDIO_TEST_WORKSPACE_HOST` to its absolute `WorkspaceHost/WpfStudio.WorkspaceHost.dll` path; the test's client uses that explicit path. The two-project linked-file sample recorded a 507 ms explicit scan after workspace load and 673 ms from an external C# model edit to refreshed diagnostics. Raw measurements are `artifacts/performance/xaml-project-analysis.json` and `xaml-project-diagnostics-portable-smoke.json`. These are small workstation samples with potentially warm compilation/file caches, not cold-start or large-workspace latency guarantees.

Project diagnostics retain project identity and analyzed-text hashes. Navigation rechecks bounded current text and selects the corresponding editor context. Context changes invalidate pending completion, hover, definition and fix requests; a final edit transaction guard prevents an accepted old fix from modifying a changed context. Build diagnostics remain a separate input to the Problems view.

Scans have explicit limits: 512 XAML file/project contexts, 1,000,000 characters per file, 8,000,000 aggregate characters and 2,000 diagnostics. Closed C# refresh uses bounded reads and fair continuation across the known inventory. Missing or unreadable model source withholds affected semantic assistance, including transitive consumers, instead of treating old types as current. Partial coverage and unavailable files remain visible. Watchers cover known local/linked files and standard ancestor configuration files, with periodic reconciliation of known sources. Detected item/configuration changes and persistent known-file deletion require workspace reload; periodic reconciliation does not promise discovery of every missed project-membership change. The engine itself can recover a known deleted/recreated DocumentId, but the Shell conservatively retains its reload requirement after detected membership loss.

These checks do not establish unlimited workspace scalability, automatic project reevaluation, disambiguation of multiple target frameworks sharing one project path, or the actual runtime DataContext. The broader language/designer goal remains active in `docs/xaml-devtools-design.md`.

## XAML DevTools: reviewed live source edits (2026-09-28)

Live XAML can now prepare a local authored property edit from the inspected value/draft, show the exact source diff, and apply it to the editor buffer with workspace undo. Literal empty text, explicit XAML null and local removal are distinct actions. Runtime property validation and authored-type matching are independent of temporary override support. The Release solution build completed with zero warnings and errors; a later caption-only App/UI rebuild was also clean.

| Check | Result | Coverage |
| --- | --- | --- |
| Core suite | 121 passed | Existing lexical source edits, explicit null with scoped namespace aliases, exact element locations, and final transaction guards after asynchronous disk checks |
| Shell suite | 237 passed | Source command gating, full scalar drafts, normalization, null/removal, stale acknowledgement/session/selection/draft states, benign refresh, authored base types, attached identities and ambiguous module rejection |
| Inspection suite | 174 passed | Real .NET 8/9/10 source validation, inherited/AddOwner/attached metadata, custom wrapper/converter/provider rejection, nullable enum converter regression, invariant conversion, validation callbacks, stale tokens/revisions and existing live inspection/transport workflows |
| Preview suite | 66 passed | Existing compiled/source preview, property override/reset, source write-back and transport regressions |
| Full loaded-window UI | 1 passed | Live source diff cancellation, stale editor/external file rejection, literal/null/removal apply and undo, local style-binding override, composite-binding replacement, runtime binding replacement during review without inspector refresh, unchanged source disk bytes and existing designer/theme/runtime workflows |
| Packaged inspection agent | 3 passed | The .NET 8/9/10 source-validation cases against the explicitly selected published startup hook/agent; overlaps the full inspection suite |
| Portable executable | Passed | First idle shell 2,013 ms, graceful shutdown 156 ms, exit code 0 and isolated profile saved |

Reports are under `artifacts/TestResults/xaml-devtools` with the `live-source-*-final.trx` prefix. The distinct full-suite total is **599 passed**, with no failures or skips. Earlier focused runs overlap these checks. `artifacts/screenshots/live-xaml-source-review.png` shows the actual loaded diff and was visually inspected. Apply changes only the editor buffer; the test verifies the inspected binding remains unchanged and the disk bytes remain original until a separate save.

The final focused UI rerun is `live-source-ui-copy-final.trx` and overlaps the full UI workflow. The portable bundle was refreshed after the final caption-only wording adjustment. `live-source-packaged.trx` explicitly selects `artifacts/WpfStudio/Inspection/WpfStudio.Inspection.StartupHook.dll` through the absolute `WPFSTUDIO_INSPECTION_HOOK_UNDER_TEST` environment variable; fixture startup verifies the loaded agent path. The actual executable smoke report is `artifacts/performance/xaml-source-writeback-portable-smoke.json`. This is an empty-shell workstation sample with potentially warm caches, not a clean-machine or designer-interaction performance guarantee.

The runtime adapter captures bounded weak observations and verifies canonical property identity and eligible authored types using metadata. It does not invoke application CLR wrappers, custom converters, or type-description providers to normalize a source value. Explicit proposed-value validation may invoke the dependency property's validation callback; it rechecks observed state afterward. Verify-only and removal skip that callback. No source operation sets the live dependency property or updates a binding source/target.

The shell checks module identity, compiled resource/PDB mapping, captured build bytes, current disk and open buffer before review and again after acceptance. A short file read lease stabilizes each verification, but is released during the human review so edits and saves can proceed. A final transaction guard rejects changes to editor/selection/draft/session state after asynchronous checks. Actual UI coverage confirms an external save remains preserved and a changed runtime binding rejects the pending proposal even without an intervening inspector refresh.

Source edits remain local to the verified authored object. They do not edit originating shared style/resource declarations, implement generalized Hot Reload, or establish provenance for loose XAML that reused a compiled resource URI. Classless dictionaries without generated symbol mappings and unsupported/ambiguous source identities remain unavailable. Save and rebuild with inspection to establish a new baseline after applying a source change. The broader language/designer goal remains active in `docs/xaml-devtools-design.md`; older checkpoint sections below describe their state at those runs.

## XAML DevTools: binding evidence and checked source navigation (2026-09-27)

Live XAML now separates current binding configuration/validation from historical WPF failure evidence. **Show XAML** checks the running module, compiled resource mapping, matching portable/embedded PDB, captured build bytes, current file and open buffer before navigating to an exact object declaration. The final Release solution build has zero warnings and errors.

| Check | Result | Coverage |
| --- | --- | --- |
| Core suite | 106 passed | Read-only build source leases, exact byte hashes including BOM/UTF-16, cancellation/release, size limits, strict object locations and existing document/edit transactions |
| Shell suite | 165 passed | Source capability gating, stale module/callback responses, changed source identity, selection and pause/resume round trips, unchanged-source refreshes, existing designer and temporary edit workflows |
| Inspection suite | 171 passed | Actual .NET 8/9/10 module identities/source hints, portable/embedded symbols and mismatched identities, bounded symbol reads, compiled resource URI mappings, URI rejection, structured missing/null/conversion/validation evidence, historical recovery/source changes and existing transport/edit/lifecycle checks |
| Focused loaded Live XAML UI | 1 passed | Actual launch, binding issue selection, exact source jump, unsaved-buffer and external-file rejection, retained edits, loaded binding details and existing temporary editing |
| Final full loaded-window UI | 1 passed | Existing workspace/designer/theme/source-write workflows plus the new navigation/details workflow and pixel scrolling through expanded historical evidence |
| Packaged inspection agent | 7 passed | Actual .NET 8/9/10 module/source metadata and structured diagnostics against the explicitly selected published agent; overlaps the full inspection suite |
| Portable executable | Passed | First idle shell 1,920 ms; graceful shutdown 141 ms; exit code 0 and isolated profile saved |

Reports are in `artifacts/TestResults/xaml-devtools`: `inspection-source-core-final.trx`, `inspection-source-shell-final.trx`, `inspection-source-inspection-full.trx`, `inspection-source-ui-focused.trx` and `inspection-source-ui-full.trx`. The UI runs overlap. Earlier failed runs identified Windows sharing-denial exception variants in a lease test, generic WPF follow-up events displacing useful missing-member evidence, a fixture distinction between conversion and exception validation rules, and pending navigation status persisting after pause. These were corrected before the final runs. The diagnostic fixture verifies that repeated inspection does not add source getter, converter, source-write or opaque validation-content formatting calls.

Screenshots `artifacts/screenshots/live-xaml-source.png` and `live-xaml-binding-details.png` show the loaded source jump and historical evidence. Object-source navigation is narrower than binding/style declaration navigation or source editing. Classless dictionaries without generated symbol mappings, missing/ambiguous/truncated symbols, unsupported qualified/resource URIs and uncaptured build inputs remain unavailable. Public WPF hints cannot authenticate that loose XAML never reused a compiled resource's base URI. Historical evidence is not a current cause determination, even when its root object still matches.

The portable package at `artifacts/WpfStudio` was refreshed after the final build. `inspection-source-packaged.trx` uses an absolute `WPFSTUDIO_INSPECTION_HOOK_UNDER_TEST` pointing into that package; fixture startup reports verify its loaded agent path. `artifacts/performance/xaml-source-portable-smoke.json` records the real executable measurement with an isolated empty profile; caches may be warm and this is not a clean-machine startup claim.

**Verify source on build** holds known workspace XAML inputs stable through the inspected rebuild. Custom targets that rewrite these files can require disabling that option; runtime inspection remains available without verified source navigation. Full language/designer acceptance and live source write-back remain open in `docs/xaml-devtools-design.md`. The older checkpoint sections below describe their state at the time of each run.

## XAML DevTools: temporary runtime property editing (2026-09-27)

Preview and running-application inspection now share the `net8.0-windows` `WpfStudio.Wpf.PropertyEditing` library. The Live XAML Properties tab validates and tries explicit temporary values, restores owned overrides, reloads changed observations and queries uncertain edit outcomes. The Release solution builds with zero warnings and errors.

| Check | Result | Coverage |
| --- | --- | --- |
| Initial complete inspection suite | 99 passed | Existing runtime/debugger/picker checks plus real .NET 8/9/10 editing and mutation transport regressions |
| Final transport and stale-token guards | 14 passed | Includes two later malformed-status acknowledgement cases and unchanged tokens across tree revisions; overlaps the initial suite |
| Operation-history limit | 1 passed | 1,024 retained operation receipts, refusal of new mutations at capacity, retained replay/status and disconnect restoration |
| Final Shell suite | 143 passed | Full values/nulls, validation without mutation, stale and newer drafts, unknown outcomes, session replacement, paused edits and tree/grid selection restoration |
| Final Preview suite | 66 passed | Existing preview/compiled/source-write workflows plus shared-editor binding restoration, model setter counts, precedence, weak collection and unsupported/oversized value cases |
| Large runtime property payloads | 3 passed | .NET 8/9/10 fixtures with 160 large Unicode properties; full values within budget, explicit omissions beyond it and continued connection responsiveness |
| Focused loaded Live XAML UI | 1 passed | Real launch, picking, validation/apply/reset, unchanged TwoWay source, resumed model updates and IDE binding-error checks |
| Final full loaded-window UI | 1 passed | Existing workspace/designer/source-write/theme workflows plus Live XAML edits and usable selected-property table after the final layout fix |
| Packaged preview integration | 25 passed | Explicit portable host process, compiled resources, property/reset RPC and source-write round trips; includes three native WPF baseline cases |
| Complete inspection suite with packaged agent | 105 passed | All inspection checks, including final transport, operation-budget and large-value regressions, against the explicitly selected portable agent |

Reports under `artifacts/TestResults/xaml-devtools` are `inspection-editing-first.trx`, `inspection-editing-final-guards.trx`, `inspection-editing-operation-limit.trx`, `inspection-editing-shell-final.trx`, `inspection-editing-preview-bounded.trx`, `inspection-editing-payload.trx`, `inspection-editing-ui-focused.trx` and `inspection-editing-ui-full-final.trx`. Focused checks overlap the full suites and are not additional independent totals. `artifacts/screenshots/live-xaml-editing.png` was visually inspected; the UI test also verifies table height and selected-row realization.

Runtime fixtures verify local/style/default/inherited restoration, local/style TwoWay source setter counts, MultiBinding/PriorityBinding identity restoration, explicit null versus empty values, complete strings, invariant numeric conversion, attached-property name collisions, application replacements and edits on a second dispatcher. Lifecycle cases distinguish cancelled queued edits from callbacks already executing, query eventual outcomes without replay, and restore overrides after detach or abrupt EOF. A throwing callback is reported as an unknown outcome. Bounded weak storage does not keep edited targets alive.

The first full loaded UI check (`inspection-editing-ui-full.trx`) exposed a real selection bug: rebuilding TreeView containers briefly set the selection to null and erased the chosen property after an edit. The fix preserves selection/drafts through this transient state, with a shell regression and a successful focused UI rerun. Initial preview failures were fixture setup errors: the animation clock had not started, and a read-only test source accidentally inherited TwoWay binding mode. Corrected fixtures assert active animation before rejection and use a dependency-property source for the weak-reference test.

The refreshed portable executable passed isolated-profile startup, settings persistence and graceful shutdown: 2,236 ms to an idle empty shell, 168 ms to exit, exit code 0 (`artifacts/performance/xaml-editing-portable-smoke.json`). These workstation samples may use warm caches and initialize no workspace or optional feature.

`inspection-editing-preview-packaged.trx` explicitly selects `artifacts/WpfStudio/PreviewHost/WpfStudio.PreviewHost.exe`; the process check verifies its actual executable path. The shared property-editing DLL hashes match in the preview bundle, inspection bundle and tested build output.

`inspection-editing-packaged.trx` passes `WPFSTUDIO_INSPECTION_HOOK_UNDER_TEST=artifacts/WpfStudio/Inspection/WpfStudio.Inspection.StartupHook.dll` as an absolute path. Real .NET 8/9/10 fixtures verify the loaded agent path; the full 105 also include pure lifecycle and transport cases. This supersedes the earlier inspection totals without adding overlapping runs together.

OneWayToSource editing remains unsupported because restoring that binding can itself write to the model. Dynamic resources, animations, complex object content and rich TextBlock replacement are also rejected for temporary edits. Editable text is limited to 65,536 characters per property and 262,144 characters per live property snapshot; excess values are explicitly omitted and disabled, while owned overrides retain reset access. Inspector cleanup restores property configuration and cannot reverse arbitrary application callbacks; a blocked dispatcher defers restoration. Runtime source hints remain unverified, and these edits do not write XAML source. Broader design fidelity, source mapping and full language/designer acceptance remain recorded in `docs/xaml-devtools-design.md`.

## XAML DevTools: binding lifecycle and runtime picking (2026-09-27)

The Release solution builds with zero warnings and errors. Binding observations now cover the live tree, including explicit style and attached-property setters, with weak expression identities and bounded rotating scans. The Live XAML pane groups issues by failure while retaining individual elements, observed failure episodes, verified recovery, removal/unload states and ended sessions. Picking and adorner highlighting operate across the target's UI dispatchers.

| Check | Result | Coverage |
| --- | --- | --- |
| Initial expanded inspection suite | 68 passed | Previous runtime/debugger/transport checks plus real .NET 8/9/10 lifecycle and picker cases, a 600-binding scan stress case and pure lifecycle state checks |
| Final lifecycle/EOF guards | 26 passed | Overlapping tracker suite plus later conflicting duplicate observations in either order, clipped input evidence, and abrupt pipe EOF with actual input-handler/adorner cleanup |
| Final Shell full suite | 136 passed | Issue grouping and element navigation, history filtering, deferred real connection, fast completed picks, stale picker/highlight responses and paused interaction |
| Full loaded-window UI after connection fix | 1 passed | Existing workspace/designer workflow, actual inspection launch, issue navigation, both themes and picking the live fixture's button |
| Final focused Live XAML UI | 1 passed | The same inspection workflow plus selected-row visibility after the final automatic tree-scroll change; overlaps the full UI case |
| Final inspection suite with packaged agent | 72 passed | Complete inspection suite against the explicitly selected portable agent, including the later lifecycle guards and abrupt-disconnect test |

Reports under `artifacts/TestResults/xaml-devtools` are `inspection-lifecycle-first.trx`, `inspection-lifecycle-final-guards.trx`, `inspection-lifecycle-shell-final.trx`, `inspection-lifecycle-ui-full-final.trx` and `inspection-lifecycle-ui-scroll.trx`. Screenshots `live-xaml.png`, `live-xaml-light.png` and `live-xaml-picked.png` are under `artifacts/screenshots`. The loaded UI checks asserted no binding errors in the IDE's controls. The picked-row screenshot was visually inspected, and the UI test asserts that the selected tree row is inside its visible viewport.

The final complete inspection report is `inspection-lifecycle-packaged.trx`. It uses `WPFSTUDIO_INSPECTION_HOOK_UNDER_TEST` pointing to `artifacts/WpfStudio/Inspection/WpfStudio.Inspection.StartupHook.dll`; real application fixtures verify the loaded agent's assembly location against the selected package. Pure tracker and negative-protocol cases are included in the 72, and overlapping earlier runs are not additional independent coverage.

The first loaded UI run (`inspection-lifecycle-ui-full.trx`) exposed an actual connection-state bug: a tracker was marked ended while its new target was still connecting. The implementation now distinguishes waiting for the first connection from a disconnected session, with a dedicated shell regression and successful focused/full UI reruns. Review also caught fast picking completion before the arm response, duplicate binding observations with conflicting evidence, and loss of removal evidence when observations are capped; regressions cover each case.

Runtime input tests use actual WPF `InputManager.ProcessInput` staging and routing in the target process, with application handler counts and actual adorner-layer inspection. They cover normal input restoration after cancel, Escape, detach and abrupt EOF across a main window, second dispatcher and popup, plus an interrupted mouse-down/up sequence. These tests do not establish physical-pointer behavior through every native/custom input system or high-DPI configuration. Highlighting requires a visible supported adorner surface.

The republished win-x64 executable passed isolated-profile startup, settings persistence and graceful shutdown: 2,005 ms to an idle empty shell, 150 ms to exit, exit code 0 (`artifacts/performance/xaml-lifecycle-portable-smoke.json`). These workstation measurements may use warm caches and initialize no workspace or optional feature.

Polling reports observed failure episodes, not failures occurring entirely between polls. General nested-path/null/conversion attribution, runtime property mutation, verified current-source mapping, broader virtualization/native-input/DPI scenarios and large multi-root scalability remain acceptance work in `docs/xaml-devtools-design.md`. No parity or superiority claim is established by this increment.

## XAML DevTools: running-application inspection (2026-09-27)

The expanded Release solution builds with zero warnings and errors. Launch-time inspection now runs in a real target application through a separate .NET 8 bootstrap/agent/protocol; it does not instantiate the preview host in that application.

| Check | Result | Coverage |
| --- | --- | --- |
| Inspection integration suite | 38 passed | Real .NET 8/9/10 DLL and apphost launches, actual DataContexts and bindings, early traces, missing CLR properties, MultiBinding child failures, style values, multiple windows/popups/UI dispatchers, removed-node identities, runtime updates and disconnect responsiveness |
| Transport/debug integration in that suite | Included above | Bad protocol/token/process identities, malformed frames and missing peers, cancellation/late responses, timeouts, debugger pause, a real 11.5-second breakpoint during handshake, inherited/profile-cleared/profile-replaced startup hooks, and independent inspector disconnect |
| Shell full suite | 129 passed | Existing shell/designer behavior plus live inspector refresh, selection races, pause/resume, removed nodes, session replacement and cancelled connection cleanup |
| Existing debugger regressions | 7 passed | Managed launch/attach, stop/detach ownership, runtime compatibility and output behavior after the launch environment and detach-capability fixes |
| Full loaded-window UI | 1 passed | Existing workspace/docking/theme/designer checks plus the actual Run with inspection command against an isolated WPF project: rebuild with source information, preserve project-file bytes, honor launch arguments, display a runtime binding failure in both themes, and disconnect without stopping the target |
| Focused Live XAML UI | 1 passed | The same new launch/inspection workflow without unrelated UI scenarios; overlaps the full UI case |

Reports are `inspection-final.trx`, `inspection-shell-full.trx`, `inspection-debugger-regression.trx`, `inspection-ui-full.trx` and `inspection-ui.trx` under `artifacts/TestResults/xaml-devtools`. Screenshots are `artifacts/screenshots/live-xaml.png` and `live-xaml-light.png`. Both UI runs asserted no binding errors in the IDE's own controls.

The final win-x64 portable package passed all prerequisite checks, including the new three-DLL inspection bundle check. Its actual executable reached an idle empty shell in 2,151 ms, saved its isolated profile, and shut down gracefully in 162 ms with exit code 0. These are workstation samples with potentially warm caches and no workspace initialized; the raw report is `artifacts/performance/xaml-runtime-portable-smoke.json`.

All 38 inspection checks passed again with `WPFSTUDIO_INSPECTION_HOOK_UNDER_TEST` set to the absolute hook path under `artifacts/WpfStudio/Inspection`. The six .NET 8/9/10 DLL/apphost cases and five real debugger cases assert the target's loaded agent assembly location matches that exact package directory, preventing development-output fallback. The report is `inspection-packaged.trx`; this overlaps the source suite rather than adding independent coverage. The rebuilt package's preview host also passed the explicit process-path/render/pick/binding/override/reset regression (`preview-runtime-package.trx`).

The initial negative-protocol run exposed an uncaught `InvalidDataException` that left handshake completion pending; it was deliberately stopped after reproducing that failure, then corrected and rerun successfully. Real debugger testing also established that the pinned netcoredbg cannot detach a process it launched even though its DAP handler reports success. WpfStudio refuses that unsupported operation before teardown and keeps the debuggee/session alive; attached-process detach is still covered. Debugger launch now isolates inherited startup hooks from the adapter while forwarding the effective hook list to the target, avoiding the adapter's append behavior. See `docs/xaml-runtime-bootstrap.md` for upstream source references.

These checks establish read-only inspection of explicitly instrumented launches on this workstation. They do not establish arbitrary attachment to an already-running uninstrumented process, runtime property editing/picking, verified current-buffer source mapping, complete failure-resolution lifecycles, trimmed/AOT or other runtime/architecture support, or clean-machine installation.

## XAML DevTools: source edits and compiled views (2026-09-27)

The final Release solution build completed with zero warnings and errors. The following full suites passed on that implementation; the focused designer run is additional workflow evidence, not another distinct test total.

| Check | Result | Coverage |
| --- | --- | --- |
| Core full suite | 72 passed | Exact source identities, versions/hashes, escaped literals, attributes/property elements/implicit content, attached-property ownership, rejected ambiguity and preservation of unrelated source |
| Shell full suite | 123 passed | Inspector validation and reviewed buffer edits, cancellation/stale review, undo, selection races, preservation of newer input during pending Try/Reset, compiled-mode state and existing shell behavior |
| Preview full suite | 47 passed | Real WPF source-edit/reload round trips, rich content, property identity collisions, nonmutating validation, compiled Window/Page/UserControl activation, absolute application pack URIs and existing host lifecycle behavior |
| Loaded-window UI | 1 passed | Full workspace/docking/theme workflow plus real source-diff approval, unchanged disk content, undo, compiled preview and disabled unsupported source writes |
| Focused designer UI | 1 passed | Same designer workflow run without the unrelated workspace/performance fixture |

Reports are under `artifacts/TestResults/xaml-devtools`: `core-writeback.trx`, `shell-writeback.trx`, `preview-writeback-final.trx`, `designer-writeback-ui-full.trx` and `designer-writeback-ui.trx`. Screenshots include `artifacts/screenshots/xaml-designer-source-diff.png` and `xaml-designer-compiled.png`. Both UI runs asserted no binding errors in the IDE's own views.

The compiled fixture deliberately throws from its project App constructor and startup handler. Successful rendering verifies that compiled application resources are loaded without executing either path, while the selected view's constructor and Loaded handler do run. Assembly hash/module provenance, fresh-process refresh, missing view types and constructor failures are covered. Compiled snapshots do not claim current-buffer source locations.

Three absolute application resource regressions were demonstrated failing before the host identity fix. They now verify compiled merged dictionaries, view-local dictionaries and `Application.GetResourceStream` resolve against the project, including source-to-compiled process restart and a view without App resources. The fixture also checks the actual entry/resource assembly identities.

Round-trip regressions check the loaded control after applying the proposed source change. Three direct WPF baseline cases separately establish that WPF normalizes entity-encoded CRLF text to LF during XAML loading, and that rich Run content can render without populating `TextBlock.Text`. Rich-content checks therefore inspect the actual Run text and formatting. Exact escaping is checked in the source; no stronger loaded-text guarantee is claimed.

The republished win-x64 application passed actual executable startup, isolated-profile persistence and graceful shutdown. This workstation sample reached an idle empty shell in 1,900 ms and exited in 141 ms with exit code 0. The raw report is `artifacts/performance/xaml-writeback-portable-smoke.json`; caches may be warm and no project or optional feature was initialized during that measurement.

The final packaged-host run passed 24 selected checks with `WPFSTUDIO_PREVIEW_HOST_UNDER_TEST` pointing at `artifacts/WpfStudio/PreviewHost/WpfStudio.PreviewHost.exe`. The explicit-host test also verified the actual process image path, preventing source-tree fallback. Coverage includes compiled resources/code-behind/absolute pack URIs, source-write round trips and render/pick/binding/reset behavior. Three selected native-WPF baseline cases run within the test process. The report is `artifacts/TestResults/xaml-devtools/preview-writeback-packaged.trx`; these checks overlap the full preview suite above.

This increment does not establish running-application inspection, custom DI/sample factories, style/resource-declaration write targets, full compiled-design fidelity, other target runtimes/architectures, or a clean-machine installation. The full-goal acceptance ledger remains in `docs/xaml-devtools-design.md`; `docs/xaml-runtime-bootstrap.md` records the next runtime integration work.

## XAML DevTools: language and isolated preview (2026-09-27)

The expanded Release solution builds with zero warnings and errors. Verification used the following full suites and targeted follow-up regressions; focused runs overlap the full suites and should not be added to them as independent test totals.

| Check | Result | Coverage |
| --- | --- | --- |
| Workspace full suite | 122 passed, 1 opt-in SDK 8 skip | Existing workspace behavior plus schema, binding, navigation and real generated/unsaved type information |
| Final XAML-focused suite | 88 passed | Includes subsequent style-setter source fixes, POCO DataContext handling and getter-only attached collections |
| Final Shell full suite | 113 passed | Editor completion/navigation/hover/checked fixes, undo, stale results and designer state tests |
| Final designer state tests | 9 passed | Includes pathless bindings and cancellation while automatic refresh is paused |
| Final preview engine/client | 18 passed | Real WPF/STA and subprocess RPC, binding status, source maps including templates, picking, reversible properties, malformed source recovery, crash/hang/cancellation/disposal and explicit-host verification |
| Loaded-window UI | 1 passed | Real workspace loading/building, both themes, docked preview, selection/property scrolling, temporary edits/reset, malformed-XAML recovery and graceful disposal |
| Published preview host | 1 focused check passed | Exact published process image, real RPC rendering/picking/source maps, binding failures, style/binding override/reset and process exit |

Reports for root-driven checks are under `artifacts/TestResults/xaml-devtools`. The preview suite also verifies that an active host does not lock project outputs: the project DLL and a referenced DLL are overwritten successfully while their shadow copies remain loaded. It verifies dependency/assets copying, rebuilt-assembly detection, incomplete-host discovery and removal of owned temporary files. A style-binding reset regression was demonstrated failing before the fix; reset now preserves `Style` precedence and subsequent source updates.

The loaded-window check captures `artifacts/screenshots/xaml-designer.png`, `xaml-designer-light.png` and `xaml-designer-layout.png`. It verifies the designer shares the bottom tool area while the source remains visible and introduces no UI binding errors.

The updated win-x64 portable package was published successfully. Its actual executable passed isolated-profile startup, settings persistence and graceful shutdown: 1,816 ms to an idle empty shell and 137 ms to exit, with exit code 0. These are workstation samples with potentially warm caches; the raw report is `artifacts/performance/xaml-portable-smoke.json`. The packaged-preview check explicitly selected `artifacts/WpfStudio/PreviewHost/WpfStudio.PreviewHost.exe` and verified the running process image, preventing silent fallback to a source-tree build.

The source-preview process runs on .NET 10 and explicitly omits code-behind handlers/application startup. These checks do not establish compiled-view fidelity, arbitrary pack-resource behavior, running-application attachment, older-runtime/architecture compatibility, full Hot Reload, or a clean-machine portable installation. Those broader acceptance items remain recorded in `docs/xaml-devtools-design.md`.

## Initial XAML language assistance (2026-09-27)

The Release solution build completed with zero warnings and errors. Validation covered the affected Workspace, Shell, and App UI suites: **176 passed**, with the existing opt-in SDK 8 check skipped (Workspace 74 passed / 1 skipped, Shell 101 passed, App UI 1 passed). Reports are under `artifacts/TestResults/xaml-language`; `shell-final.trx` includes the final saved-and-closed XAML issue regression.

- 31 semantic cases cover scoped design/runtime declarations, typed templates, inherited/partial/referenced members, exact UTF-16 and entity-encoded spans, unfinished binding completion, replacement in the middle of a member, and conservative handling of unknown sources, collections, styles, converters, and unavailable generator output.
- Real worker tests exercise actual Toolkit-generated properties and commands, unsaved C# changes, restart/replay, discard/close restoration, and linked XAML with different owning project types.
- Editor/shell tests cover semantic completions, immediate stale-diagnostic removal, refresh after C# changes, disconnection, offline framework/resource suggestions, Problems/WPF Issues projection, and removal of obsolete index errors after save/close. The loaded-window UI smoke check passed.
- Release output was used because an existing running app held the Debug output files open. Suite invocations disabled MSBuild node reuse to avoid background build nodes retaining redirected output streams. These initial checks covered source-language assistance; the later isolated-preview increment is recorded above.

## UI overhaul (graphite theme, custom title bar)

The `ui-overhaul` branch replaces the VS2013 docking look with the studio's own graphite theme, draws the title bar with `WindowChrome`, restructures the menus, and adds the command center, fuzzy command palette, editor context bar, and a new Start page. It was validated on the same workstation on 2026-09-26 with a Debug build.

- **Test suites:** Core 24/24, Workspace 41/41 (the isolated SDK 8 check is skipped by design), Database 41/41, Shell 89/89 (four new checks cover palette ranking and modes, fuzzy scoring, related-file discovery, and direct theme selection), App UI 1/1. The loaded-window UI check still asserts no binding errors across both themes.
- **Runtime:** 16/17. `TerminalIntegrationTests.UnicodeAndControlCTravelThroughThePseudoconsole` timed out in this validation session. It fails the same way on the unchanged `main` branch in the same session, which runs through a remote automation shell, so it is environmental and unrelated to these view changes. Re-run it from a normal interactive terminal before release.
- **Screenshots:** the title bar is WPF content now, so every capture under `artifacts/screenshots` includes the menu, command center, and caption buttons. New captures: `command-palette.png`, `quick-open.png`, `new-item.png`, `change-preview.png`, and `sql.png`.
- **Real window:** the built executable was launched with an isolated profile and probed with `WM_NCHITTEST`. The empty title bar returns `HTCAPTION` (drag, double-click, and system menu), the maximize button returns `HTMAXBUTTON` (Windows 11 Snap Layouts), and the menu and close button return `HTCLIENT`. When the window is maximized, its content stays within the monitor work area; the 8 px frame overhang that Windows adds is compensated.

## Automated checks

The expanded Release suite passed **210 distinct checks**: Core (24), Workspace (41 plus the isolated SDK 8 check), Runtime (17), Database (41), Shell (85), and App UI (1). The initial full solution run passed 208 with no failures, followed by the final 85-check Shell run (including a new shutdown regression) and the loaded-window UI check after integration fixes. The SDK 8 check is intentionally skipped by the regular solution invocation and passed separately with the isolated toolchain. Reports are under `artifacts/TestResults/expanded-final`, `artifacts/TestResults/expanded-final-ui`, and `artifacts/TestResults/sdk8-final.trx`. The Release solution build completed without warnings or errors.

The updated portable executable passed actual startup, prerequisite, isolated-profile persistence, and graceful-shutdown checks. The final UI test used the **published WorkspaceHost** to load and build the sample and load the 20-project fixture. It also verified that package actions stay inside the viewport, feature tabs own their save/close behavior, saved layouts preserve the active tab, and all Git tab templates load without binding errors.

- Document saves preserve encoding, reject conflicting external changes, retain newer edits during saves, and recover unsaved content. Multi-file changes reject stale snapshots before modifying buffers. Undo removes pending generated files without deleting saved files.
- Workspace integration uses real SDK evaluation, Roslyn, WPF-generated source, Toolkit generators, linked files, solution/project formats, custom configurations, launch profiles, cancellation, and failed-load fallback. Completion cache and build-output limits have flood regressions.
- The isolated SDK 8 test pins `global.json` to 8.0.425, builds WPF/Toolkit using that SDK, starts the .NET 10 worker against MSBuild 8, and verifies generated members, diagnostics, and completion. SDK 9 selection is tested separately.
- Debugger tests run real netcoredbg sessions against .NET 8, 9, and 10 WPF fixtures. They exercise breakpoints, async continuations, stepping, locals, evaluation, exception information, missing symbols, attach/detach, and owned-process cleanup. Stopping or disposing an attached session preserves the target process.
- Terminal tests use real ConPTY and WebView2: Unicode, Ctrl+C, resizing, sustained output, search, renderer reparenting, a forced renderer crash, and cleanup. A crashed renderer produces an error and releases its owned shell rather than blocking indefinitely.
- WPF tests cover resource scope and precedence, linked XAML, cycles, uncertain runtime resolution, entity offsets, safe resource rename, metadata-preserving build actions, compiler-aware scaffolding, binding suggestions, and view/code-behind/view-model navigation.
- SQL tests use a disposable LocalDB instance for authentication failures, cancellation, shared-session `GO` batches, temporary tables, multiple results, line mapping, and truncation. Aggregate result/message limits drain extra output without preventing later statements from executing. Profile encryption, CSV, saves, external changes, themes, and recovery have separate tests.
- The loaded-window smoke test opens and builds CounterApp through the real workspace worker, loads both themes, exercises overlays and a real prompt dialog, checks document closing, and restores serialized docking layouts. It verifies tool/document bindings and SQL F5 routing with no binding errors.

Additional feature regression coverage:

- Packages: SDK 8/10 command selection without an implicit browsing restore, enabled/disabled source parsing, semantic version ordering, multi-framework direct-reference inventory, central-version/property fallback, shell-free argument handling, save/removal guards, cancellation, and stale-response rejection after switching feeds or workspaces. The real CLI fixture builds tiny local package archives and uses a private package cache to verify install, evaluated inventory, central-version update, removal, and restore without an internet feed. Restores retain configured source mappings. A failed or cancelled mutation still invalidates the workspace because the CLI may already have modified files.
- Git: real disposable repositories and a local bare remote verify literal paths, Unicode/renames, initial commits, staging/unstaging, preservation of later working edits, staged-only commits, history/diffs, branch and dirty-tree guards, fast-forward fetch/pull/push behavior, cancellation, workspace-switch isolation, and credential redaction. Hosted remote authentication is not established by these local-remote tests.
- ColtonGPT: simulated OpenRouter responses exercise streaming, Unicode, multiline events, cancellation, bounded responses/history, catalog filtering, authentication/credit/rate-limit errors, and interrupted streams. Settings tests verify Windows user-scoped API-key protection, removal, and validation. View-model tests verify that editor content is opt-in, request previews match sent context, no chat requests happen automatically, and New chat clears sharing/history. No live model request has been verified without a user-provided API key.
- Refactoring: semantic tests exercise local `var`/explicit-type changes, unsafe conversions, anonymous/ref locals, type-name collisions, unused-import removal, preserving comments/directives, and cancellation. Existing document transactions provide version checks, preview, and undo for these operations.
- Expanded UI checks cover package/Git/ColtonGPT pane bindings, settings and request previews, vector file/component icons, WPF Explorer categories and resource-reference details, editor/tree/tool context menus, and breakpoint state presentation in both themes. Since the UI overhaul, the screenshots include the custom title bar; only the Windows resize border and shadow are outside the capture.

Run the reproducible checks:

```powershell
dotnet test WpfStudio.sln -c Release --logger trx --results-directory artifacts/TestResults
./tools/Measure-Performance.ps1
./tools/Publish.ps1 -Zip
./tools/Smoke-Portable.ps1
```

## Performance samples

After the expansion, the updated portable executable reached its idle shell in **1,442 ms**, used **158.9 MiB** of working set before a workspace or optional session was opened, and shut down in **134 ms** with exit code 0. This is one workstation sample with possibly warm caches, not a cold-start guarantee. Raw results are in `artifacts/performance/expanded-portable-smoke.json`. The latest `ui-measurements.json` includes the expanded UI checks before loading the fixture, so its test-process memory is not an isolated optional-feature cost.

These baseline workstation measurements precede the package/Git/ColtonGPT expansion and are not general guarantees or measurements of the new panes. The fixture contains 20 restored WPF projects and 5,000 authored source files. File navigation becomes available before semantic loading completes.

| Measurement | Observed | Scope |
| --- | ---: | --- |
| Portable executable start to idle shell | 1,440 ms | Empty isolated profile; OS/.NET caches may be warm |
| Empty portable shell working set | 158 MiB | Actual executable, before opening a workspace |
| Graceful portable shutdown | 120 ms | Exit code 0, settings saved, no owned children left |
| Shell construction to rendered idle | 876 ms | Loaded-window test; excludes process/CLR startup |
| First navigable file tree | 15 ms | Initial filesystem tree for the fixture |
| Complete semantic workspace | 21.4 s | Evaluation, generated documents, and language workspace |
| Warm completion p95 | 27.9 ms | 25 requests after warm-up |
| Shell test process working set | 234.4 MiB | Includes test runner and previous smoke checks |
| Workspace worker working set | 245.7 MiB | Same loaded-window fixture run |
| Largest UI dispatcher heartbeat gap | 116 ms | During fixture loading |

Raw results: `artifacts/performance/results.json`, `ui-measurements.json`, and `portable-smoke.json`; `ui-measurements.json` is refreshed by each UI check and now describes the expanded shell. The warm-completion benchmark, loaded-window benchmark, and portable startup check are separate runs. The portable package includes copies under `validation/`.

Optional features are measured separately. The first terminal became ready in approximately 573 ms, adding about 10.1 MiB to its test host; its WebView2 environment used about 288.5 MiB across five processes, and Command Prompt used about 5.5 MiB. The WebView2 environment can be shared between terminal sessions. The debugger adapter used about 45.5 MiB while paused in a .NET 10 WPF fixture; that excludes the debuggee. Host deltas include JIT, GC, and test activity and should not be interpreted as isolated component allocations. Raw samples are in `terminal-feature.json` and `debugger-feature.json`.

The first-query SQL harness sample used 25.6 MiB of private memory after execution. Its before/after delta was negative because of transient runtime/test memory, so it does not establish an isolated SQL feature overhead. `sql-feature.json` records this limitation; SQL Server process memory, result grids, and the main IDE were outside that sample.

## Remaining manual acceptance

- Run the portable package on a clean Windows 11 x64 machine without Visual Studio installed. Runtime SDK discovery uses `dotnet`; no Visual Studio or `vswhere` discovery is required in the implementation.
- Move floating windows between physical monitors with different DPI settings.
- Exercise long-lived sessions and full-screen terminal applications on the intended workstation.
- Check corporate SQL Server authentication, encryption/certificate configuration, latency, and representative schemas. Automated SQL execution uses disposable LocalDB rather than a production database.
- Configure a real OpenRouter key through **Tools > Settings**, select an available model, and verify live streaming, provider-specific limits, and cancellation. No live-provider success is claimed by simulated transport tests.
- Exercise company NuGet sources and credential providers. V3 browsing has no private-feed sign-in UI; CLI install/restore uses existing NuGet configuration. Verify repository-specific conditional/imported references and shared central-version changes against the intended projects.
- Verify hosted Git authentication with the developer's configured credentials. The pane does not supply interactive sign-in, merge/rebase resolution, or force-push workflows; use the terminal for those operations.
- Measure optional package/Git/ColtonGPT overhead separately on representative workloads. Previous terminal/debugger/SQL samples and aggregate UI-test memory do not establish overhead for the new tools.

Static XAML assistance deliberately leaves runtime-dependent bindings/resources uncertain. Pack-URI generation uses the owning assembly and evaluated Link path for linked assets. If project evaluation cannot supply that path, refresh the workspace after resolving its SDK/evaluation diagnostics.
