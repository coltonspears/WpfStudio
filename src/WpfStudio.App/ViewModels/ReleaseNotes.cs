namespace WpfStudio.App.ViewModels;

/// <summary>One entry on Help > What's new.</summary>
public sealed record ReleaseNote(string Date, string Title, IReadOnlyList<string> Highlights);

/// <summary>What changed recently, newest first. Add an entry when a release-worthy change merges.</summary>
public static class ReleaseNoteCatalog
{
    public static IReadOnlyList<ReleaseNote> All { get; } =
    [
        new("Unreleased", "Work on one project of a large solution",
        [
            "Build > Build project (Ctrl+B) builds the project of the file you are editing with the projects it references. Right-click a project and choose Project only to build it without them.",
            "Settings > Debugging > Before running, build chooses whether F5 and Ctrl+F5 build the startup project and its references, only the startup project, or nothing.",
            "Choose projects to load, on the solution's context menu, loads only the projects you pick and what they reference, so a large solution opens faster. Unload project and Load project change it one project at a time, and the choice is kept for the next time.",
            "Visual Studio solution filters (.slnf) open like solutions, and Save as solution filter writes one of the loaded projects.",
        ]),
        new("Unreleased", "A list of your tests",
        [
            "View > Tests lists the xUnit, NUnit and MSTest tests of the solution. Run or debug one, a class, a project or all of them, run only those that failed, or the same ones again.",
            "Select a test to read its message, output and stack trace. A click on a call opens the line.",
            "Run test and Debug stand above every test in the editor, beside what it did last. Ctrl+Shift+T runs the test around the caret.",
        ]),
        new("Unreleased", "Coding agents in the IDE",
        [
            "View > Agents runs Claude Code, Codex, Cursor, Gemini, GitHub Copilot, Aider, opencode or an agent of your own in a terminal tab, in the solution's folder. It takes the place of ColtonGPT.",
            "Send to agent (Ctrl+Shift+A) saves your files and types the current file and selected lines into the agent's prompt, without pressing Enter. The Problems and Tests panes can hand over a problem or a failed test.",
            "With WpfStudio's tools on, Claude Code and Codex sessions connect to them without the token on a command line. Settings > Agents sets each agent's program and arguments.",
            "ColtonGPT is gone, and its saved OpenRouter key is deleted the first time this version starts.",
        ]),
        new("Unreleased", "Errors in files you don't have open",
        [
            "Problems now lists the C# errors an edit causes in closed files, in the same project and in every project that depends on it, without a build. Undo the edit and they go.",
            "Dependent projects are checked when you pause, and only after a change they can see. Problems says how many are still to be checked.",
        ]),
        new("Unreleased", "Coding agents work through the IDE",
        [
            "An agent connected under Settings > Agents (MCP) can now read the Problems list, the tests and their results, your open documents with their unsaved edits, and the language service's references, implementations and hover text.",
            "It can rename across C# and XAML, which you accept in the change review, format a file, and set breakpoints, step and evaluate in the debugger. You see each of these where you would have done it yourself.",
            "Building and running tests is a new level, Build and test, which is off until you turn it on. Starting the program under the debugger needs Start programs.",
        ]),
        new("Unreleased", "Faster ways through code",
        [
            "Postfix templates: after a dot in C#, the list also offers to wrap what is before it. orders.foreach becomes a loop, ready.if a condition and GetOrders().var a variable, with the names ready to change.",
            "Shift+Alt+= extends the selection to the next larger piece of code or markup, and Shift+Alt+- goes back.",
            "A bar beside the scroll bar marks the whole file's problems, the lines changed since the last commit and the selected word. Alt+PgDn and Alt+PgUp go from one problem to the next.",
            "Alt+\\ lists the types and members of the file, Ctrl+E the files you were in, and Ctrl+Shift+Backspace returns to your last edit.",
            "Code > Open copied stack trace finds the lines of your solution in a stack trace from a log or bug report.",
            "In a XAML Grid, Ctrl+. inserts or removes rows and columns and renumbers the cells. Cells outside their Grid and unused namespace aliases are pointed out, and a missing xmlns can be added from the type that needs it.",
            "The marker bar and the postfix templates can be turned off in Settings > Text editor.",
        ]),
        new("Unreleased", "Tests, a runner and OAuth 2.0 in the API client",
        [
            "A request's Tests section checks the status, time, headers, body or a JSON value of each response, and captures values into variables for the requests after it. Results show beside each row and on the response.",
            "Run sends a whole collection or folder, as many times as you like, and saves the results as JSON or JUnit XML.",
            "OAuth 2.0 sign-in with client credentials, a password or the browser with PKCE; tokens are renewed when they expire and protected like the other credentials.",
            "curl commands, .http files and the test scripts of Postman collections import; collections export as .http files or Postman collections; Copy as writes curl, PowerShell, C#, JavaScript or Python.",
            "Header suggestions, GraphQL bodies, a preview of what the address resolves to, and a JSON tree, search and image preview for responses.",
        ]),
        new("Unreleased", "Symbol directories for the designer",
        [
            "Settings > Symbol directories lists folders the XAML designer searches for assemblies that a project's build output and references do not provide, such as a vendor library installed outside the solution.",
            "The folders are searched last and in the order listed, so nothing in them replaces a library the build provides. A preview's diagnostics name every library it took from one.",
            "An open preview follows a change to the list. The debugger does not use these folders: it reads PDB files from beside each assembly.",
        ]),
        new("Unreleased", "Choose instead of typing",
        [
            "In the designer and in Live XAML, a property whose values are known, such as an enumeration, a bool, a colour, a brush or a font weight, is edited in a dropdown that lists them; colours show a swatch. Typing anything else, such as a binding or a resource, still works.",
            "The designer's Compiled mode lists the project's views and its application XAML, and the artboard size keeps to what the preview can draw.",
            "The SQL Server connection form lists saved servers, local servers and your LocalDB instances, and reads the server's databases when you open the database list.",
            "The Git pane says why a new branch name would be refused as you type it, the New WPF item form does the same for a name, and the New task form offers the workspace's folders for the working folder.",
            "The performance profiler offers well-known event providers as a checklist with a level each, beside the text that can still name any other.",
        ]),
        new("Unreleased", "A quicker start",
        [
            "WpfStudio, the designer's preview host and the profiling worker are now compiled ahead of time, as the language worker already was, so they no longer compile their own code each time they start. A published package shows its window about a tenth sooner.",
            "The download is about 21 MB larger for it.",
        ]),
        new("Unreleased", "Files and projects in Solution Explorer",
        [
            "Right-click a project or folder to add a class, interface, record, enum, struct, folder or empty file, or to copy in an existing file. The name is checked as you type, the new type gets the folder's namespace, and it opens with the caret inside it.",
            "Rename (F2), Delete (Del), Cut, Copy and Paste (Ctrl+X, Ctrl+C, Ctrl+V), Duplicate and drag and drop work on files and folders. A view's code-behind goes with it, renaming Customer.cs can rename the class Customer and its uses after review, open tabs follow with their unsaved text, and a delete goes to the Recycle Bin after a question that says what goes.",
            "A name that is taken is never overwritten: you can keep both or stop. Moving a C# file to another folder offers to change its namespace to match.",
            "Add project reference shows the solution's other projects as a checklist and turns off any that would make the projects depend on each other. On the solution, Add creates a project from the installed dotnet templates or adds an existing one, and Remove from solution takes a project out without deleting its files.",
            "Legacy project files, which list every file, are edited for each change after you review the edit.",
        ]),
        new("Unreleased", "Performance profiler for .NET Framework",
        [
            "The performance profiler now records .NET Framework applications too, with Windows event tracing: the same timeline, flame graph, call tree, hot spots, events and findings, and the same tools for coding agents. Recordings are standard .etl files.",
            "Windows lets only an administrator record this way, so WpfStudio has to be started as administrator for it. A process you cannot record yet says so in the process list.",
            "In these traces the time a thread spent on a processor and the time it waited are both measured. Code outside .NET is shown by its module, as [native code in clr.dll].",
            "Settings > Agents (MCP) shows the setup text for Cursor and VS Code as it should be pasted, instead of escaped characters.",
        ]),
        new("Unreleased", "Performance profiler, and tools for coding agents",
        [
            "Tools > Performance profiler records a running .NET application, or starts one to capture its startup, and shows where the time went. The process is not paused, and recordings are standard .nettrace files.",
            "A thread timeline coloured by what each thread was doing, a flame graph, a call tree and hot spots, by CPU, active, blocked or wall-clock time, or by allocations, lock waits and exceptions. Drag across the timeline to look at one slow moment; click a thread to follow it.",
            "Findings point out UI freezes, threads blocked on tasks, lock contention, GC pauses and exception storms with their evidence. Every garbage collection, exception, lock wait and activity is listed with its exact duration and stack.",
            "Open any method to see who calls it and what it calls, go to its source, and compare two recordings to see what a change made slower or faster.",
            "Settings > Agents (MCP) lets a coding agent such as Claude Code use these tools through the Model Context Protocol: record and read traces, snapshot the managed heap, find declarations and show you a file or a trace. It is off by default, listens on this computer only and requires a token.",
            "WpfStudio now also needs the ASP.NET Core 10 runtime, which the .NET 10 SDK installs.",
        ]),
        new("Unreleased", "Local history",
        [
            "WpfStudio keeps a version of the workspace's files each time you open, save or reload them, before a refactoring or another program changes them, and when unsaved edits are discarded, so what Git never saw can still be brought back.",
            "File > Local history… (Alt+Shift+H) shows a file's versions by day and compares the selected one with the current text or the version before. Restoring puts it in the editor as one change that Ctrl+Z undoes, and nothing is saved until you save.",
            "The workspace history lists recent versions of every file, deleted files included, and what changed since a label you put on it.",
            "History stays on this computer in WpfStudio's data folder, never in the repository, for 30 days unless you choose otherwise. Files that usually hold secrets, build output and binary files are not kept.",
        ]),
        new("Unreleased", "Check for updates",
        [
            "Help > Check for updates asks GitHub for the newest WpfStudio release and shows its notes. Nothing is sent until you ask.",
            "Update and restart downloads the release, checks its SHA-256 hash, closes WpfStudio after asking about unsaved work, replaces it and starts it again with the same workspace and files.",
            "If a file cannot be replaced, the update is undone and the previous version starts again. A build from source, or a folder you cannot write to, is pointed at the release page instead.",
            "WpfStudio now has a version number, shown in Help > About: it rises with each merged pull request, and each release is published on GitHub with both packages.",
        ]),
        new("Unreleased", "DevOps workbench for Azure DevOps and GitHub",
        [
            "Tools > DevOps works with the pull requests, work items and pipelines of the Git pane's repository on Azure DevOps Services and Server, and on GitHub and GitHub Enterprise Server as pull requests, issues and Actions.",
            "It signs in with what Git Credential Manager already keeps for the remote, or with a personal access token that is checked first and saved encrypted for your Windows account. Access and settings lists what the token can and cannot do.",
            "Review pull requests: files and their diffs, comment threads with replies (and resolving them on Azure DevOps), checks and policies, votes, completing with a merge strategy, auto-complete, drafts, and checking out the branch. New pull request starts from the current branch with a title and linked work items taken from it.",
            "Run saved and built-in work item queries, search, open a work item to change its state, assign it, comment or start a branch for it, and create work items or issues.",
            "Follow pipeline runs as they go, open a failed run on its first failed step with the log, then queue, cancel, retry and approve runs. The Git pane shows the current branch's pull request.",
        ]),
        new("Unreleased", "Code coverage",
        [
            "The Tests pane runs the selected tests, or all of them, with coverage. The test at the caret and the failed tests have the same command in the command palette and the Build menu.",
            "A bar beside each line in the editor says whether it ran: green, amber when some of its branches were never taken, red when no test reached it. Alt+Shift+PageDown and Alt+Shift+PageUp go to the next and previous code that did not run.",
            "The coverage view shows line and branch coverage by assembly, namespace, type and method, how much of what you changed since the last commit is covered, and which files were edited since the run. Export it as Cobertura XML or an HTML page.",
            "Projects that reference coverlet.collector are measured with coverlet, the others with the Microsoft collector of Microsoft.NET.Test.Sdk 17.3 or later. The last result comes back when the solution opens again.",
        ]),
        new("Unreleased", "API client and C# model generation",
        [
            "Tools > API client sends HTTP requests: an address bar kept in step with the Params table, headers, JSON, text, XML, form and file bodies, bearer, basic and API-key sign-in, and a response viewer with timing, headers, cookies and Copy as curl.",
            "Save requests in collections and folders, switch between environments of {{variables}}, and find every request you sent in History. Open tabs come back with their unsaved edits.",
            "Import OpenAPI 3.0, 3.1 and Swagger 2.0 documents in JSON or YAML, from a file or a URL, into a collection with a request per operation. Postman collections and environments import too.",
            "Generate C# for System.Text.Json or Newtonsoft.Json from OpenAPI schemas, a response or any JSON sample, or a JSON Schema, with quicktype's options and a live preview. Save one file or one per type into your project.",
            "Settings > Network chooses the proxy for the API client, ColtonGPT and runtime downloads, with hosts that skip it and sign-in. A collection or a single request can use its own proxy, or none.",
        ]),
        new("Unreleased", "Performance report",
        [
            "Help > Performance report shows where the time went since the last report: how long the UI thread kept input waiting, each input event and dispatcher operation under the name of the code that ran, each language worker request as the IDE and as the worker saw it, preview requests and Code Assist runs.",
            "Operations that take longer than they should are written to Logs/performance.log in the data folder as they happen, with what the garbage collector did meanwhile. A stall of half a second or more is also noted in Output.",
            "The measurements stay on this machine and contain names and durations only: no source text, file names or keys.",
        ]),
        new("Unreleased", "Find unused XAML",
        [
            "WPF > Find unused XAML… opens a Cleanup tab in WPF Explorer that lists, for the whole solution or one project, StaticResource lookups that will fail at run time, resources nothing uses, dictionaries nothing merges, keys declared twice in the same set of merged dictionaries, x:Name values nothing refers to and unused namespace aliases.",
            "Each finding is Certain or Likely, with the reason. Resources in a library no project here references or in a theme dictionary are at most Likely, as is every unused resource when a file could not be read. A key or name that any C# file mentions is not reported, and neither is a lookup that could resolve somewhere the analysis cannot follow.",
            "Remove… deletes the selected resources, names and aliases in one edit you review first, and refuses a file that changed since the analysis. Ignore hides a finding for this workspace, and Copy report and Export… give the findings as Markdown or JSON.",
        ]),
        new("Unreleased", "Design-time data in the XAML designer",
        [
            "d:DataContext works in the designer. {d:DesignInstance Type=vm:OrdersViewModel} fills the view model with sample values chosen from its property names and types, without running its constructor, so a view model that needs services still previews with lists, names, dates and totals. IsDesignTimeCreatable=True shows the instance its own constructor builds.",
            "CreateList, d:DesignData files, d:ItemsSource=\"{d:SampleData ItemCount=5}\" and any markup extension in a d: attribute (Binding, StaticResource, x:Static) are supported.",
            "A view that declares no DataContext is drawn with sample values from the view model its name pairs it with: OrdersView with OrdersViewModel, MainWindow with MainViewModel. Turn this off under Preview settings.",
            "The designer toolbar names the data a preview is drawn with, and its tooltip lists each design-time data source with its line. Declare writes a view model matched by name into the view as d:DataContext, after you review the change.",
            "A preview that fails because of a design-time value is shown without design-time values, with the reason as a warning.",
            "Completion, hover, F12 and binding diagnostics follow a d:DataContext declared with x:Static, StaticResource or Binding, as they already did for d:DesignInstance.",
        ]),
        new("Unreleased", "Tasks, debugger options and runtime checks",
        [
            "Tasks in Visual Studio Code's tasks.json format, from .vscode/tasks.json and .wpfstudio/tasks.json in the repository and tasks.json in your profile. Run them from View > Tasks, the command palette (Task: ...) or Build > Run build task. Each run gets its own terminal tab; dependencies run together or in order, and the $msCompile problem matcher puts compiler errors in Problems.",
            "Tasks > New task fills in a task with a form, tries it with Test run, and saves it to the repository or your profile after you review the change.",
            "Settings > Debugging turns Just My Code, stepping over properties and operators, and stopping at entry on or off for programs F5 starts. The Debugger pane lists loaded modules and whether their symbols loaded.",
            "Opening a solution checks that the runtimes its programs need and the SDK its global.json asks for are installed. A banner lists what is missing and installs it from Microsoft's official installer after checking its SHA-512 hash.",
        ]),
        new("Unreleased", "Quieter typing",
        [
            "Reference counts and Git history above declarations no longer flicker on every character.",
            "Editing a method body or a comment no longer re-analyzes other open files or the project's XAML, and only searches again for declarations whose names the edit used. On large solutions this is most of the work a keystroke caused.",
        ]),
        new("Unreleased", "A more useful completion list",
        [
            "The C# completion list shows a glyph for each entry's kind and its namespace or containing type, never cuts a name off, and describes the selected entry beside the list with its signature and documentation.",
        ]),
        new("Unreleased", "Faster solution opening",
        [
            "A solution whose project files changed opens from its saved project model in seconds. MSBuild corrects it in the background, and Output says when it is out of date.",
        ]),
        new("Unreleased", "Workbench essentials",
        [
            "File > Close solution closes every tab and unloads the solution, returning to the start page.",
            "Window menu: close all tabs, other tabs, saved tabs, or tabs to the right of the active one.",
            "Problems can be searched (prefix a term with - to exclude it), narrowed to errors, warnings or messages, and scoped to open files or the current file.",
            "Solution Explorer has a filter box that shows matching files and dependencies with their folders expanded.",
            "Solution Explorer nests code-behind under its XAML, Designer files under .resx, and partial files such as ShellViewModel.Tools.cs under their main file. Turn this off from the Solution Explorer toolbar.",
            "Help > About shows the version, runtime and data folder, with a button that copies them for bug reports.",
        ]),
        new("2026-10-28", "Editor polish and settings",
        [
            "Restyled code folding.",
            "Quick Info on hover for C# symbols.",
            "Rebuilt settings window.",
        ]),
        new("2026-10-28", "Faster startup and preview dependencies",
        [
            "Preview loads referenced controls and resources through the owning project's dependencies.",
            "Cached project model at startup, refreshed by MSBuild in the background.",
            "Git history above members, and a reload prompt for files changed outside WpfStudio.",
            "Support for legacy .NET Framework projects and their references.",
        ]),
        new("2026-10-26", "Code intelligence and Git",
        [
            "CodeLens reference counts for C# and XAML.",
            "Git change margin, blame and merge resolver, with Azure DevOps remotes.",
            "Debugger installer for netcoredbg.",
        ]),
        new("2026-10-07", "Memory profiler performance",
        [
            "Live snapshot loading went from 63 s to 6 s, with faster queries.",
        ]),
    ];
}
