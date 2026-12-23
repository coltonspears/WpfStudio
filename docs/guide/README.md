# WpfStudio user guide

**[Watch the guide online](https://coltonspears.github.io/WpfStudio/guide/)** to search 114 narrated clips, from half a minute to three minutes long, by topic, command or version, or watch a whole chapter as one narrated demo. The same player works offline: open `docs/guide/index.html` in a browser from a local copy of the repository. Keep this folder together. No server or sign-in is needed. The videos are stored with [Git LFS](https://git-lfs.com/): install it before you clone, or run `git lfs pull` in an existing copy. A WpfStudio release package leaves them out: its copy of the guide plays them from the online one, so it needs a connection. On GitHub, open the chapters below and play or download the MP4 linked beside each task, or the full demo at the top of a chapter.

This guide covers the IDE through **0.1.68**; the player opens with [what's new in it](whats-new.md). Check **Help › About WpfStudio** before following a newer feature. The guide flags tools absent from **0.1.19** and tools with additional options in 0.1.54. Shortcuts assume the default keymap. **Ctrl+Shift+P** opens the command palette even if a menu has moved.

## Start with a small project

1. On Windows, launch WpfStudio and choose **Open the CounterApp sample** on the Start page. To open another workspace, press **Ctrl+Shift+O** and select a solution or project. See the [setup instructions](../../README.md#run-from-source) for prerequisites.
2. Check the startup project, Debug configuration and target framework. Restore packages and press **Ctrl+Shift+B**. Open Output for the build log or Problems to jump to a diagnostic.
3. Use **Ctrl+P** to find MainWindow.xaml and **Shift+F7** to split the preview. Change a label and check the view. Undo the practice edit with **Ctrl+Z**.
4. Open CounterViewModel.cs, put a breakpoint on the increment with **F9** and press **F5**. Install the debugger if prompted. Click Increment in the running app. Step with **F10** and stop with **Shift+F5**.
5. For editing, testing, logs and API development, switch to the [Order Desk exercises](examples/README.md). They include a test project, playlist, local API contract, data rows and import examples.

## Find a task

| Chapter | Clips | What you can do |
| --- | ---: | --- |
| [What's new](whats-new.md) | 1 | See what the latest version adds, in one video |
| [Workspace and navigation](workspace.md) | 10 | Open projects, jump around code, restore tabs and layouts, change shortcuts and preview Markdown, tables and pictures |
| [Editing and C# analysis](editor.md) | 9 | Use multiple carets, refactor methods, measure complexity and test a regex |
| [More editor tools](code-tools.md) | 10 | Trace types, read decompiled code, insert snippets and fix diagnostics |
| [Authoring XAML](xaml.md) | 14 | Add controls, edit bindings, restructure a grid and extract a view |
| [Preview and live inspection](preview.md) | 10 | Check variants, compare snapshots and follow a failing binding |
| [Projects, packages and builds](projects.md) | 9 | Set launch order, inspect services, manage secrets, time builds and publish |
| [Debugging and diagnostics](debugging.md) | 7 | Step through code, inspect values and stacks, filter logs and use Hot Reload |
| [Tests and benchmarks](testing.md) | 8 | Run a playlist, investigate flaky tests, measure coverage and record UI tests |
| [Git and collaboration](git.md) | 9 | Read diffs, recover work, plan a rebase and inspect pull requests or builds |
| [API client](api.md) | 17 | Import a contract, run a mock, test responses, call services and generate models |
| [Tools and profiling](tools.md) | 10 | Run tasks, configure agents, query SQL Server and investigate memory or CPU use |

## Reading the clips

In the player, online or offline, press **/** to search for a command, shortcut or phrase, then **Enter** to open the first match. **Esc** clears the search while the search box has focus. Choose **Added after 0.1.19** to explore newer topics. A chapter's full demo counts as newer when any of its topics is, and marks those topics in its list. Select a numbered time beside the video to play from that step. On a narrow screen, use **Topics** to open the chapter list. The player follows your system's light or dark theme; the round button at the top right switches it, and the browser remembers the choice.

Each chapter except What's new opens with a **full demo**: all of its clips in one video, with a short spoken link before each topic. Select a topic beside the video to jump to it. Desktop players such as VLC also list the topics as chapters.

Clips are narrated sequences of WpfStudio screens with on-screen steps and close-ups. Turn on captions in the player, or open **Narration transcript** below a clip, to read the narration. Numbered steps cover the workflow without video. A **Setup tour** shows how to locate or configure a command and can stop before execution, for example before publishing or changing Git history. Thread and value inspection use sample debugger data. Some preview, profiler and DevOps clips use earlier WpfStudio captures, so labels and sample projects can differ.

Use a copy of a project for editing exercises. Check the target before running a task, sending requests, publishing, executing SQL or applying a workspace edit. To try an operation without keeping it, cancel the review before applying.

Each change to this folder on `main` publishes it to GitHub Pages through the Pages workflow (`.github/workflows/pages.yml`). To see the site as Pages serves it, run `tools/Build-GuideSite.ps1 -Output <empty folder>` and serve that folder.

For deeper investigations, see [XAML inspection](../xaml-feature-tour.md), [memory investigations](../memory-profiler.md), [performance traces](../performance-profiler.md), [DevOps](../devops.md) and [agents and MCP](../mcp.md).
