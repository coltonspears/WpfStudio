# Visual Studio extensions (VSIX) in WpfStudio: plan and state

**Status, 2027-01-01: stages 1 to 8 are built, except the separate host for .NET Framework extensions.** Twelve real extensions have been tried. Eleven were seen doing their main job, and the twelfth got as far as could be checked. See [where it stands](#where-it-stands). How to use it and how to write extensions is in [Extensions](extensions.md).

## The short version

- **It can work.** An unmodified, compiled Visual Studio extension already ran outside Visual Studio in a test: it initialised, registered its commands, saved a setting, wrote to its output pane and opened its tool window. A second one drew highlights and squiggles in a WpfStudio-style editor.
- **How:** WpfStudio supplies its own assemblies under the names extensions look for (`Microsoft.VisualStudio.Shell.15.0` and so on). They translate each call into a neutral contribution model that WpfStudio owns. Visual Studio's format is the first reader of that model. WpfStudio's own richer extension API is the second.
- **Where extensions run:** inside WpfStudio on .NET 10 first, each in its own load context. A separate .NET Framework process comes later, for extensions that need it.
- **Where they come from:** the [Open VSIX Gallery](https://www.vsixgallery.com), private galleries, or a file from the publisher.
- **The hard limits are legal, not technical.** WpfStudio can't use the Visual Studio Marketplace, Microsoft's SDK assemblies, or extensions published by Microsoft or GitHub. See [ground rules](#ground-rules).

## Where it stands

"Checked" means automated tests with extensions written for them, unless it says more. [The list of real extensions](extensions.md#extensions-that-were-tried) says what each one does here.

| Stage | Built and checked | Left |
| --- | --- | --- |
| 1. Read any VSIX | Manifest, `.pkgdef`, menu table, editor parts, compatibility report, command-line report with a ranking. The gallery client was tried on the live gallery, and the report on ten packages from it. | About 20 more packages for the test set |
| 2. Openings in the shell | Command registry, places in the menus, second toolbar, panes at run time, settings pages, info bars, Problems sources | |
| 3. First extensions run | Packages, services, commands, settings, tool windows, output, theme colors, Extensions page, safe mode. `SsmsResultsGrid` and ten extensions from the gallery do their main job in WpfStudio, unmodified. | |
| 4. Solution, documents, build | `IVsSolution`, hierarchies, running documents, selection, DTE with events, Error List, builds, entries that extensions add to Solution Explorer. Extensions built on `Community.VisualStudio.Toolkit` run. | |
| 5. The editor | Buffers, tags, adornments, margins, command filters. Random edits keep both text models in step. Extensions learn what kind of word stands where. Editors that an extension puts into its own window. | Line transforms, virtual space, texts shown with parts left out or put in |
| 6. Language features | Completion, tooltips, signatures, light bulb, outlining, CodeLens, language servers, TextMate grammars | Grammar injections, more of CodeLens |
| 7. Breadth | The newer extension model, generators, templates, debugger hooks. Snippets, analyzers and themes. Brokered services, through which the halves of a newer extension talk to each other. | **The .NET Framework host** |
| 8. Beyond Visual Studio | Own API with a package and a sample, the bridge, tools for agents, line suggestions | Publishing the two packages on nuget.org |

**Typing.** In a C# file of 3,000 lines one character took 0.4 to 0.6 ms without extensions, 0.6 to 1.2 ms with the extension session running, and 2.6 to 3.5 ms with nine editor parts from Microsoft-style samples (medians on one machine).

### The .NET Framework host is not built

Extensions that need .NET Framework itself don't run. Two things stand in the way:

- **A decision about keys.** .NET Framework refuses a stand-in unless it carries the public key of the assembly it stands for, and that key is Microsoft's. Signing with only the public half works technically. Whether WpfStudio may hand out assemblies marked with Microsoft's key needs someone qualified. The other way is to change each extension's references in memory as it loads, which alters somebody else's program.
- **Size.** Every call between the extension and the window would cross two processes, including drawing in the editor.

The report names extensions that need it. Count them in the test set before deciding. None of the first ten does.

### What turned out differently

| Planned | Built |
| --- | --- |
| One project per stand-in assembly | Two: `WpfStudio.VisualStudio.Compat` and `WpfStudio.VisualStudio.Editor`. At run time a small assembly under each of Microsoft's names forwards to them, so a new name costs nothing. |
| `NotSupportedException` and a log entry for what is missing | "Not implemented", as a result or an exception. Known gaps are also marked on the stand-ins themselves, and the report reads those marks. |
| Nothing for a type that WpfStudio lacks | .NET refuses to load a class that names a missing type, so one gap could stop a whole extension. WpfStudio now makes a placeholder for it in memory while the extension loads. Using it fails with a message that names it. |
| AvalonEdit's document and Microsoft's text model side by side | As planned. Microsoft's MIT source is in `third_party/vs-editor-api`, unchanged. |
| No extension code at start-up | Commands, panes and settings wait until they are used. Editor parts are put together once, so one installed later needs a new start. |
| The newer model in a process of its own | It runs inside WpfStudio, like the rest. An extension of that kind can freeze or crash the window, which it can't in Visual Studio. |
| A setting that is off until stage 3 is done | No setting. Nothing runs until something is installed. |

### What real extensions taught

Each of these faults was WpfStudio's, and none had shown up with extensions written for the tests. All are fixed.

| Found with | Fault |
| --- | --- |
| Several | One missing type stopped the whole extension. Hence the placeholders above. |
| Several | Large menu tables weren't read. They come in several packed chunks, and those made for the tests had one. |
| VSClock | Libraries for .NET Framework with `init` properties didn't load |
| VSClock | Its package starts when no solution is open. WpfStudio started such packages only once that became true again, which is never when the window opens with a solution. They now start with the window. |
| Image Preview | The text of an open file couldn't say which file it is in the older form, which the Community Toolkit asks for. The preview stayed at "Loading preview…", though the same code gave its picture in a test. |
| Copy Branch Name | The id of "a repository is open" was wrong, and the window said so only once the Git pane had been used |
| Max Line Length | Editors didn't pass on what `.editorconfig` says |
| CodeShot | Extensions weren't told when a pane or document came to the front |
| File Explorer, its info bar | **An interface must repeat what it inherits.** Visual Studio's do, and .NET doesn't look for a method of an interface in the ones it extends. The report knows this rule now. |
| Rainbow Braces | Extensions couldn't ask what the editor itself knows about the text, such as where a comment is |
| Blue Steel | A theme that names no color for the editor became dark, though it builds on the light one |
| The report itself | The command-line tool didn't know the libraries that WpfStudio ships, such as Roslyn, and called them missing |

## Ground rules

These come from Microsoft's published terms, read on 2026-12-31. They are a developer's reading, not legal advice. Have them checked before a public release that includes this feature.

| Rule | Why |
| --- | --- |
| Never download from the Visual Studio Marketplace, and never build a gallery from its data. Use galleries to which publishers upload themselves, or a file they hand out. | The [Marketplace terms](https://www.nuget.org/policies/Terms) allow its offerings only in Microsoft's own products, and forbid scraping it or feeding other products from it. They don't claim to govern what a publisher hands out directly. |
| Never ship or load Microsoft's SDK assemblies, even where Visual Studio is installed. Never decompile them. | The [SDK licence](https://www.nuget.org/packages/Microsoft.VisualStudio.SDK/18.13.1091/License) limits use to Visual Studio and bars reverse engineering. |
| Write the stand-ins from public documentation, source under the MIT or Apache licence, and what extensions themselves ask for. Record the source of each. | Keeps the work clean and easy to defend. |
| Refuse extensions published by Microsoft or GitHub, such as Copilot, and say why. | The same Marketplace terms bar those outside Microsoft's products. Whether that holds for a copy from another source is unclear, so the safe answer is no. |
| Show each extension's own licence at install. | It governs use. Many open-source ones allow any use. Some commercial ones name Visual Studio only. |
| Use WpfStudio's own icons for `KnownMonikers`. | Microsoft's icons are not ours to ship. |

What can be used freely: [vs-editor-api](https://github.com/microsoft/vs-editor-api) (MIT, archived), [VS-MEF](https://github.com/microsoft/vs-mef) (MIT) and `Microsoft.VisualStudio.Threading` (MIT, already in WpfStudio through StreamJsonRpc).

**The galleries.** The [Open VSIX Gallery](https://www.vsixgallery.com) has Visual Studio extensions that their publishers upload, and a public feed. It publishes no terms for programs that read it, so ask its owner before a release that depends on it. [Open VSX](https://open-vsx.org) has extensions for VS Code only, which can't run here.

**Licences.** WpfStudio is under the MIT licence, in the repository's `LICENSE` file. `THIRD-PARTY-NOTICES.md` lists what it contains, and `src/WpfStudio.VisualStudio.Compat/SOURCES.md` where the names and numbers of the stand-ins come from.

## What was tested

These tests came before the first line of product code, on 2026-12-31, with temporary programs.

| Question | Result |
| --- | --- |
| Does a compiled extension run against assemblies we wrote? | **Yes.** `SsmsResultsGrid` (52 SDK types, 66 members) ran unmodified on .NET Framework 4.8 and on .NET 10. Its package, commands, settings, output pane, options page and tool window all worked. |
| Can the stand-ins be unsigned? | **On .NET 10, yes. On .NET Framework, no.** It refuses anything without Microsoft's public key. That is one reason to start on .NET 10. |
| Can we read where an extension's menu items go? | **Yes.** The compiled menu table is packed with [Xpress Huffman](https://learn.microsoft.com/openspecs/windows_protocols/ms-xca/), which Windows can unpack. Menus, groups, buttons, placements, visibility rules and key chords were all readable. |
| Can editor extensions draw in AvalonEdit? | **Yes.** An extension compiled against the real VS 2022 SDK, shaped like its own adornment template, found its view through MEF and drew highlights and squiggles that followed typing. |
| What does that cost while typing? | About 0.1 to 0.3 ms more per character for that small extension, in a file of 3,000 lines. The timings were noisy: enough to rule out a design problem, not a performance promise. |
| Does XAML load when an extension has its own load context? | **Yes,** with one limit: when two extensions ship the same XAML library, the one loaded first fails to find its resources. |
| Does WpfStudio survive an exception on an extension's own thread? | **Yes,** with .NET 10's `ExceptionHandling.SetUnhandledExceptionHandler`. |

Three lessons that change how tools must be built:

1. **An assembly's metadata doesn't show everything an extension uses.** The first tool window failed on `VsBrushes`, which appears only in compiled XAML. Anything that measures needs must also read compiled XAML and attribute arguments.
2. **Extensions expect libraries that Visual Studio happens to ship,** such as `System.Memory` on .NET Framework. The host needs a list of them.
3. **Text-relative drawings must move with their lines.** The first version left them one line behind after an insert. Details like this decide whether an extension feels right.

## How often each hook is used

Public C# files on GitHub that mention each name, counted 2026-12-31. These are files, not extensions, so copies of Microsoft's samples inflate some rows, and `DialogPage` probably matches unrelated code too. Use the order, not the numbers. `tools/VsixReport --ranking` counts real packages instead.

| Area | Most used first |
| --- | --- |
| Package and commands | `AsyncPackage` 6,784; `OleMenuCommandService` 5,336; `ProvideMenuResource` 3,464; `BeforeQueryStatus` 2,580; `ProvideAutoLoad` 1,996 |
| Options and windows | `DialogPage` 8,848; `ToolWindowPane` 2,948; `ProvideOptionPage` 1,640; `WritableSettingsStore` 518 |
| Shell services | `IVsHierarchy` 9,104; `IVsSolution` 4,632; `IVsUIShell` 3,352; `VsShellUtilities` 3,276; `IVsRunningDocumentTable` 1,664; `IVsOutputWindowPane` 1,644; `KnownMonikers` 1,470; `IVsMonitorSelection` 1,060; `EnvironmentColors` 1,046 |
| DTE automation | `DTE2` 1,130; solution events 1,112; build events 527 |
| Editor | `IOleCommandTarget` 2,696; `ITaggerProvider` 1,338; `IViewTaggerProvider` 908; `IWpfTextViewCreationListener` 705; `AdornmentLayerDefinition` 591; `IClassifierProvider` 515; margins 378 |
| Language features | `ILanguageClient` 740; outlining 341; completion 291 and 128; Quick Info 197; light bulb 134; CodeLens 71 |
| Whole frameworks | `VisualStudioWorkspace` 3,360; the new `Microsoft.VisualStudio.Extensibility` model 2,408; `Community.VisualStudio.Toolkit` 2,176 |

The pattern is clear: commands, options, tool windows and the solution come first, drawing in the editor second, completion and CodeLens last.

## Architecture

```mermaid
flowchart TB
  VSIX[".vsix file"] --> Reader["Package reader<br/>manifest, pkgdef, menu table, MEF index<br/>runs no extension code"]
  Reader --> Report["Compatibility report"]
  Reader --> Model
  subgraph Process["WpfStudio, .NET 10"]
    Ext["Extension<br/>own load context"] --> Stand["Stand-in assemblies<br/>Microsoft.VisualStudio.*"]
    Stand --> Model["Contribution model<br/>commands, panes, options, diagnostics, editor parts"]
    Own["WpfStudio's own API"] --> Model
    Model --> Shell["Shell, editor, workspace"]
  end
  Old["Separate .NET Framework host<br/>not built"] -.->|RPC| Model
```

### The one design rule that matters most

**The contribution model is WpfStudio's, in WpfStudio's terms.** The stand-ins translate into it, and nothing in the shell or editor ever sees a Visual Studio type. That is what lets a later stage offer more than Visual Studio does without reworking this one.

### The projects

| Project | Holds |
| --- | --- |
| `WpfStudio.Extensions` | Package reading, the gallery client, the installed extensions, the comparison with what WpfStudio offers, and the translation into contributions. No WPF. Never runs extension code. |
| `WpfStudio.Extensibility` | The contribution model and the interfaces to the IDE. Also the package that WpfStudio's own extensions are written against. |
| `WpfStudio.Bridge` | What a Visual Studio extension can reference to use more in WpfStudio. .NET Standard 2.0, no dependencies. |
| `WpfStudio.VisualStudio.Compat` | The stand-ins for the shell, DTE, settings and the newer model. Microsoft's names, so its own analyzer settings. |
| `WpfStudio.VisualStudio.Editor` | The stand-ins for the editor: Microsoft's MIT source, and our own types for the parts never published. |
| `WpfStudio.Extensions.Host` | Load contexts, packages, services, editor parts, and the runners for the newer model and for WpfStudio's own API. Talks to the IDE only through narrow interfaces. |
| `WpfStudio.LanguageServers` | The language-server client and the TextMate engine |
| `WpfStudio.App/Features/Extensions` | The Extensions page, and the adapters that fill menus, panes, settings and the editor |
| `WpfStudio.Extensions.Tests` | The tests, with small extensions compiled for them |

Nothing new went into `ShellViewModel`. Features ask through injected interfaces and hear news through `IMessenger`, as the style guide says.

### Life of an extension

1. **Install.** Show the report, publisher and licence, and ask. Then unpack to the data folder, with checks for paths that escape it.
2. **Index.** Save what it contributes, so start-up reads one small file.
3. **Start-up.** Menus, panes and keys appear from the index. **No extension code runs,** so an installed extension doesn't slow start-up.
4. **First use.** A command click, a shown pane, a matching file type or an auto-load rule loads the DLL.
5. **Trouble.** An exception is caught, logged against the extension and shown once. A crash during start-up starts the next session with that extension off.
6. **Update or removal.** Takes effect at the next start. WPF keeps assemblies alive, so unloading one in place is not promised.

### Why inside WpfStudio first, and not in a separate process

WpfStudio isolates previews, profiling and the language worker, so this departs from its habit on purpose.

| | Inside, .NET 10 (chosen first) | Separate process |
| --- | --- | --- |
| Editor drawings, margins, pop-ups | Real WPF elements in the real view | Need pictures or embedded windows per element |
| Calls such as "which project owns this file?" | Direct | A round trip each, or a full mirror of IDE state |
| A hung extension | Freezes the IDE, as in Visual Studio | Still a risk for tool windows: embedding joins the two input queues |
| A crash in managed code | Caught | Contained |
| A crash in native code, or a stack overflow | Takes the IDE down | Contained |
| Extensions that need .NET Framework | Don't run | Run |

Two things soften the downside. The IDE side is reached only through interfaces that carry plain data, so a second host stays possible. And `UiThreadMonitor` can name the extension that held up the UI thread.

### Rules for the stand-ins

- **Never pretend.** A member that isn't supported returns "not implemented" or throws `NotSupportedException`, and is logged. Silent success would corrupt work in ways nobody can trace.
- **Answer from memory.** Extensions call synchronously on the UI thread. Nothing there may wait for the language worker or MSBuild.
- **Survive a model refresh.** WpfStudio swaps its `WorkspaceSnapshot` by itself. Anything that outlives one call identifies files and projects by path.
- **Share XAML libraries.** When two extensions ship the same one, load the higher version once for both. If that breaks one, it waits for the separate host.

## Stages

The plan as it was written, kept because its checks are still the goal. [Where it stands](#where-it-stands) says which are met. Sizes compare stages with each other and are not dates.

### Stage 1: read any VSIX (small)

Open a package, show what it contains, and say how well it would work. **Runs no extension code**, so it's safe to ship early.

- Readers for the manifest, `.pkgdef`, menu table and MEF parts
- An API-use analyser that covers metadata, compiled XAML and attributes, and .NET Framework calls that .NET 10 lacks
- A compatibility report: each API marked works, partial or missing
- The same report as a command-line tool, run over a folder of packages to rank what to build next

**Done when** every package in the test set parses, and each menu table in the fixtures matches its `.vsct` source.

### Stage 2: openings in the shell (medium)

No extensions yet. Each item also improves WpfStudio by itself, and they can be built side by side with stage 1.

- A command registry with ids, state and visibility, read by the palette and the keymap
- Named places in the main menu, the context menus and a second toolbar
- Panes registered at run time, with a placeholder when a saved layout names one that isn't there
- Options pages, info bars and Problems sources as lists that can grow
- Messages for documents opening, closing and becoming active, and for every way a build can end

**Done when** a test adds one of each at run time, restarts, and finds them where they were.

### Stage 3: the first extensions run (large)

Packages, services, threading, commands, menus, output, status bar, message boxes, settings, options pages, tool windows and theme colours. Also the Extensions page, a safe mode that starts without extensions, and switching off an extension that crashed.

**Done when** `SsmsResultsGrid` opens its tool window inside WpfStudio, and at least five open-source extensions of the command, options or tool-window kind do their main job. Until then the feature stays behind a setting that is off.

### Stage 4: solution, documents and build (large)

`IVsSolution`, `IVsHierarchy`, the running document table, selection, DTE with its events, the Error List and builds. The measure here is `Community.VisualStudio.Toolkit`: extensions ship it inside their own package, so once what it calls works, everything written on it gets much closer.

**Done when** the toolkit's solution, document and build features pass against the sample solution, including after a project refresh.

### Stage 5: the editor (large)

Text buffers, MEF, content types, classifiers, taggers, squiggles, adornments, margins, view listeners and command filters.

**First task, before anything else:** put Microsoft's MIT text model beside AvalonEdit's document and keep the two in step under random edits, undo and split views. The editor test above used a small stand-in of ours, so this is the largest assumption still open. If it fails, our own snapshots over AvalonEdit are the fallback.

That source covers the text model, tagging and completion contracts. It doesn't include the WPF view, and it stops at 2022, so later members have to be added.

**Done when** the adornment, classifier, margin and error-tagger samples work, and typing costs nothing measurable with no editor extension installed.

### Stage 6: language features (large)

Provider lists for completion, hover, signature help, light bulb and outlining; then a language-server client and TextMate colouring on top of them. CodeLens last. WpfStudio gains most here even without extensions: one language server brings a whole new language.

### Stage 7: breadth (large, in any order)

- The separate .NET Framework host, built on the preview host's two-domain design. It needs Microsoft's public key on the stand-ins, so check that legally first.
- The new `Microsoft.VisualStudio.Extensibility` model. It was designed to run outside Visual Studio's process and Microsoft now recommends it, but its contracts need a study of their own.
- Single-file generators, project and item templates, and debugger hooks

### Stage 8: beyond Visual Studio

WpfStudio's own extension API on the same contribution model: modern .NET, dependency injection, view models and messages. It can offer what Visual Studio's can't:

- The XAML designer, previews and live inspection
- Binding diagnostics and profiler results
- Tools for coding agents through the existing MCP server
- Code Assist

The bridge back to VSIX: a small package that a normal Visual Studio extension can reference. In Visual Studio it does nothing. In WpfStudio the same extension lights up with the extra features. Authors then don't have to choose.

### Content that runs no code (small, any time after stage 1)

Snippets (WpfStudio already reads `.snippet` files), Roslyn analyzers (the worker can take extra ones) and colour themes. Good early wins, since there is nothing to crash.

## Keeping it honest

These are goals. Twelve packages have been tried by hand so far, and [their levels are in the guide](extensions.md#extensions-that-were-tried). Nothing checks them automatically yet.

- **A test set of real extensions.** About 30 open-source ones with permissive licences, across all kinds, taken from their own publishers and pinned by version and hash. Each gets a level: reads, loads, starts, does its main job.
- **The level is published** in a table in the docs, and a pull request that lowers one fails.
- **Budgets:** start-up with ten extensions installed and unused stays within measurement noise; typing with none stays unchanged.

## Risks

| Risk | What keeps it in check |
| --- | --- |
| The API is endless | Only build what the test set ranks highest. The report tells users the truth before they install. |
| One extension makes WpfStudio look broken | Caught errors name the extension. Safe mode. Off after a crash. |
| Extensions have the user's full rights | Say so at install and ask. This is no worse than Visual Studio and no better. |
| Text models drift apart | A test with random edits keeps them in step. Either model can rebuild the other. |
| Real extensions fail on .NET 10 more often than hoped | Of the first twelve none failed because of .NET 10. The rest of the test set decides whether the separate host comes. |
| Microsoft's terms change, or the reading is wrong | Ground rules in one place, and a legal check before release. |
| A huge branch that never lands | Small pull requests, each useful or invisible by itself. |

## Menu table format

Worked out from tables compiled from our own sources. `CommandTableReader` reads them. All numbers are little-endian.

- **Resource:** `Menus.ctmenu`, a byte array inside the package's `VSPackage.resources` or `_EmptyResource.resources`. A 4-byte length may come before the table, so look for `CFCT`.
- **Header:** 20 bytes: `CFCT`, version 5, the unpacked size, and the header's own length (20) at offset 12.
- **Chunks:** the table follows in chunks of up to 0xFFFE unpacked bytes. Each has 16 bytes in front: what looks like a checksum, the unpacked size, a second checksum, and the packed size. Our own small tables fit in one chunk. Real ones need two or three, because `Community.VisualStudio.VSCT` adds the names of all of Visual Studio's ids.
- **Unpacking:** `RtlDecompressBufferEx` with format 4.
- **Sections:** `Symb` (names of GUIDs and ids, then the GUID list), `Menu`, `Grup`, `Cmmd`, `Bimp` (icon strips as bitmaps), `Plac`, `Visi`, `Keys`, and `SymR`, which closes a section.
- **References to GUIDs** are 2-byte positions in the GUID list, counted from 1.
- **A group:** GUID, parent GUID, id, parent id, flags, priority.

Combo boxes and `UsedCommands` are read but not used. Not seen yet: tables from other compiler versions.

## Decisions for Colton

| Decision | State |
| --- | --- |
| Inside WpfStudio first, or a separate process first? | Inside, on .NET 10 |
| Which gallery? | Open VSIX Gallery, and private ones |
| Copy Microsoft's MIT editor source into the repository? | Done, in its own folder with its notice |
| Which licence does WpfStudio get? | MIT was put in as the usual choice for a tool that others build on. Change it before the first release if you want another. |
| Download open-source extensions for the test set? | Ten were, on 2027-01-01. They aren't in the repository. More need a new yes. |
| Build the .NET Framework host? | **Open.** It needs the decision about keys, and the test set says how much it would bring. |
| Who checks the legal reading? | **Open.** Someone qualified, before a public release |

## Not checked

- Real extensions beyond the twelve. The report was right about those in direction, not in detail: one that it calls partly supported works, and so do others with parts missing.
- Names and numbers that Microsoft's public pages don't show. `SOURCES.md` lists them; each could be wrong without a test noticing.
- CodeLens and grammars of an extension on the screen. They are covered by tests only.
- How extensions behave under WpfStudio's own control styles, beyond the few seen so far.
- Whether extension authors want this. Asking two or three of them would help.
