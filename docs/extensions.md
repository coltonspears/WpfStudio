# Extensions

WpfStudio runs extensions made for Visual Studio (`.vsix` files) and extensions made for WpfStudio itself. This page covers installing them, what to expect from Visual Studio's, and how to write your own.

- [Install and manage](#install-and-manage)
- [What works, and what doesn't](#what-works-and-what-doesnt)
- [Extensions that were tried](#extensions-that-were-tried)
- [Write an extension for WpfStudio](#write-an-extension-for-wpfstudio)
- [Use WpfStudio's features from a Visual Studio extension](#use-wpfstudios-features-from-a-visual-studio-extension)
- [Check a package from the command line](#check-a-package-from-the-command-line)

**Status: written on 2027-01-01.** Twelve finished Visual Studio extensions have been tried in WpfStudio, and [eleven of them were seen doing their main job](#extensions-that-were-tried). Everything else was checked with extensions written for the tests. Expect gaps with others, and read the report before you install.

## Install and manage

Open **Extensions > Manage extensions…**.

| Tab | What it does |
| --- | --- |
| **Browse** | Searches the [Open VSIX Gallery](https://www.vsixgallery.com), where publishers put their Visual Studio extensions themselves. Filter by a topic, sort by date, name or publisher, and choose an extension to see its screenshots, licence, size and links. |
| **Installed** | Turns extensions on and off, removes them, and installs a `.vsix` file from disk. |
| **Galleries** | Adds private galleries: any Atom feed in the form that Visual Studio reads. |

**What is fetched while you browse.** The list, and the icon of each row that comes into view, come from the gallery. When you choose an extension, its details come from the gallery, its readme from the address the gallery gives for it, and the screenshots in that readme from beside it or from GitHub. Pictures from other sites are left out.

Before anything is installed you see how well the extension is expected to work, what is missing, its publisher and its licence. Nothing of the extension runs until you choose **Accept and install**.

**Extensions have your rights.** They run inside WpfStudio, as they do inside Visual Studio: they can read and change your files and use the network. WpfStudio says so each time and can't limit it. Install only what you trust.

**Packs.** Some extensions do nothing themselves and bring others together. WpfStudio lists those others after the install, and you decide about each one, because each has its own publisher and licence. **Other extensions…** on the **Installed** tab opens the list again.

**Shortcuts.** The commands of extensions stand in **Settings > Keyboard shortcuts** beside WpfStudio's own, and can be given any shortcut there.

**Themes.** The themes of an extension appear under **Settings** and in the command palette (**Ctrl+Shift+P**, then type `theme`).

**When something goes wrong**

- An error in an extension is caught and written to **Output**, with the extension's name.
- An extension that was running when WpfStudio ended unexpectedly is turned off at the next start. **Installed** says so, and you can turn it on again.
- Start WpfStudio with `--safe-mode` to run no extensions at all.

Changes to what is installed may ask you to start WpfStudio again. Extensions live in the `extensions` folder of WpfStudio's data folder.

**What WpfStudio won't install or use**

- Extensions published by Microsoft or GitHub. Their terms allow them in their own products only.
- Microsoft's Visual Studio Marketplace, for the same reason. If an extension is only there, ask its publisher for the file.
- [Open VSX](https://open-vsx.org). It has extensions for VS Code, which are a different kind and don't run here.

## What works, and what doesn't

Each package is compared with what WpfStudio offers, and the result is one of these:

| Result | Meaning |
| --- | --- |
| **Should work** | Everything it uses is supported. |
| **Should work in part** | It should run, and some of its features won't work. |
| **Probably won't work** | Much of what it needs is missing. |
| **Not allowed here** | Its publisher's terms don't allow it in other products. |

The comparison reads the package and runs none of it. It can't tell whether a supported feature does exactly what the extension hopes for.

**A missing part doesn't stop the rest.** Where an extension names a type that WpfStudio doesn't have, a placeholder takes its place. The extension starts, and only what uses that type fails, with a message in **Output** that names it.

| Area | Supported | Not supported |
| --- | --- | --- |
| Commands and menus | Buttons, menus, toolbars, context menus, shortcuts, lists that change, states and visibility rules | Combo boxes. What belongs in a menu WpfStudio doesn't have goes into **Extensions**. |
| Windows and settings | Tool windows with their toolbars, options pages, settings stores, settings that an extension describes in a file, info bars, message boxes, status bar, output panes, the names of Visual Studio's colors, brushes, fonts and styles | Floating tool windows: they open docked, as tabs |
| Solution and documents | Solution, projects, items, selection, open documents, builds, the DTE object model, the Error List, entries that an extension adds to Solution Explorer, with their menus, search and dragging | Changing project properties that WpfStudio doesn't know, solution folders, Visual Basic projects |
| Editor | Text buffers, classifiers, taggers, squiggles, adornments, margins, command filters and handlers, outlining, what kind of word stands where, rules from `.editorconfig`, editors that an extension puts into its own window | Virtual space, line transforms, editors that show a text with parts left out or put in. The kinds of words are those the editor colors, so a class and a field aren't told apart everywhere. |
| Help with code | Completion, tooltips, signature help, light bulb, CodeLens, navigation, language servers, TextMate grammars | Debug adapters, grammar injections, CodeLens outside C# files |
| Debugger | Start, stop, step, breakpoints by file and line, stack, locals, evaluation, events | Setting the next statement, attaching, several debugged programs |
| Files and templates | Single-file generators, project and item templates with their wizards, snippets, Roslyn analyzers, color themes | Visual Basic templates, T4, source generators |
| The newer extension model | Commands, menus, tool windows, dialogs, prompts, documents, editor listeners, language servers, output, services that one part offers and another asks for (brokered services) | Its settings and project-query services, taggers, CodeLens, services of another process, its own process: it runs inside WpfStudio |

Three limits come from how WpfStudio is built:

- **Extensions run on .NET 10.** Most that were compiled for the .NET Framework run unchanged. One that uses something .NET 10 no longer has, such as .NET Remoting or several application domains, doesn't. The report names it.
- **Parts for the editor are put together once,** when the first is needed. Install an extension with such parts after that and WpfStudio asks for a new start.
- **Pictures of Visual Studio's image catalogue** are replaced by WpfStudio's own where one fits. Otherwise there is none.

## Extensions that were tried

All were run unmodified on 2027-01-01. All but SsmsResultsGrid come from the [Open VSIX Gallery](https://www.vsixgallery.com), and ten of those were chosen for variety.

| Extension | Result | |
| --- | --- | --- |
| SsmsResultsGrid | **Works** | Its command, settings and tool window |
| Blue Steel Theme Pack 1.0.56 | **Works** | All eight themes are offered. Parts of Visual Studio's window that WpfStudio doesn't have stay plain. |
| CodeShot 1.0.40 | **Works** | Takes a picture of the editor in its tool window |
| CsProjFormatter 0.2.18 | **Works** | Sorts the entries of every project |
| Max Line Length 1.0.12 | **Works** | Draws its line where `.editorconfig` says. Its reflowing wasn't tried, and for Visual Basic it can't work. |
| Rainbow Braces 1.0.178 | **Works** | Turn off **Colour brackets by nesting** in the settings, or both color the same braces |
| Image Preview 1.0.60 | **Works** | Shows the picture, PNG or SVG, when the pointer is over its path |
| File Explorer 1.0.21 | **Works** | Its folder stands in Solution Explorer, with its menu and search. Dragging within it wasn't tried. |
| VSIX Tree Viewer 1.0.46 | **Works** | Shows the content of a built package below its project |
| VSClock 1.3.26 | **Works** | The clock in the status bar, and its settings |
| F# Interactive (Modern) 0.1.76 | **Works** | Runs code, sends it from a script, completes, and stops at breakpoints in a script. Its notebooks weren't tried. |
| Copy Branch Name 1.0.4 | Probably works | Its command appears when a repository is open. Running it wasn't tried, because it overwrites the clipboard. |

**F# Interactive:** while its setting **Replace the built-in F# Interactive** is on, its command **Send to F# Interactive** does nothing, because it leaves that to a command of Visual Studio that WpfStudio doesn't have. Turn the setting off and give **Send to F# Interactive** a shortcut, such as **Alt+Enter**. WpfStudio colors F# files by itself. It has no completion or error checks for them.

## Write an extension for WpfStudio

WpfStudio's own API uses current .NET: constructor injection, view models, messages and plain classes. [The to-do sample](https://github.com/coltonspears/WpfStudio/tree/main/samples/TodoExtension) uses nearly all of it in about ten small files.

The package isn't on nuget.org yet. Make it from a clone of the repository and put the folder in your `NuGet.config`:

```powershell
dotnet pack src/WpfStudio.Extensibility -c Release -o C:\Packages
dotnet pack src/WpfStudio.Bridge -c Release -o C:\Packages
```

**The project.** Building it also makes the `.vsix` file, beside the library.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <UseWPF>true</UseWPF>
    <StudioExtensionId>Contoso.Hello</StudioExtensionId>
    <Title>Hello</Title>
    <Description>Greets you.</Description>
    <Authors>Contoso</Authors>
    <Version>1.0.0</Version>
    <StudioLicenseFile>LICENSE.txt</StudioLicenseFile>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="WpfStudio.Extensibility" Version="0.1.86" />
  </ItemGroup>
</Project>
```

Keep `StudioExtensionId` the same over all versions. `StudioLicenseFile` is the text people see before they install, so don't leave it out.

**The start.** One class says what the extension adds:

```csharp
public sealed class HelloExtension : IStudioExtension
{
    public void Configure(IStudioBuilder studio)
    {
        studio.Services.AddSingleton<IGreeter, Greeter>();
        studio.AddSettings<HelloSettings>("Hello");
        studio.AddCommand<HelloCommand>(new CommandOptions("Say hello")
        {
            Places = [MenuPlaces.Tools]
        });
        studio.AddPane<HelloView, HelloViewModel>(new PaneOptions("Hello"));
        studio.AddPart<HelloTools>();
    }
}
```

| Call | Adds |
| --- | --- |
| `Services` | Your own services. Other extensions don't see them. |
| `AddCommand`, `AddMenu` | Commands in the menus and the command palette |
| `AddPane` | A pane from a view and its view model |
| `AddSettings` | A settings page that WpfStudio draws from a plain class. Ask for it as `IOptions<T>`. |
| `AddOptionsPage` | A settings page you draw yourself |
| `AddPart` | Anything else, connected by the interfaces it implements |

**What a constructor can ask for**

| From | You get |
| --- | --- |
| `WpfStudio.Extensibility.Ide` | The solution, open documents, builds, the debugger, problems, output, status bar, dialogs, panes, progress, theme |
| `WpfStudio.Bridge` | The XAML designer, previews, the running application, binding problems, performance recordings |
| `IMessenger` | News: a document opened or changed, a build ended, the debugger stopped, settings saved |

**Parts that help with code** implement an interface from `WpfStudio.Extensibility.Languages`: completion, tooltips, signatures, actions, navigation, lenses, regions or rewriting. An `ILineSuggester` from the bridge suggests how a line goes on, before Code Assist is asked.

**Tools for coding agents** are methods with an attribute. An agent that is connected to WpfStudio sees `ext_list_todos`:

```csharp
[AgentTool("list_todos", "Lists the TODO comments of the open files.")]
public Task<IReadOnlyList<Todo>> ListAsync() => …
```

Agents call on a background thread. Use the dispatcher for anything that belongs to the window.

To try it, build, choose **Extensions > Manage extensions… > Installed > Install from a file…**, and start WpfStudio again when it asks.

## Use WpfStudio's features from a Visual Studio extension

`WpfStudio.Bridge` lets one extension do more in WpfStudio and work as before in Visual Studio. It targets .NET Standard 2.0, needs no other library, and goes into your package like any other.

```csharp
if (WpfStudioIde.Find<IXamlPreviews>() is { } previews)
{
    var preview = await previews.DrawAsync(new XamlPreviewRequest(path), cancellationToken);
}
```

In Visual Studio `Find` returns null, so the code is skipped.

| Interface | Offers |
| --- | --- |
| `IXamlDesigner` | What the designer shows, its selection and properties |
| `IXamlPreviews` | A picture of a view, with edits that aren't saved |
| `ILiveApp` | The elements and properties of the application that runs |
| `IBindingProblems` | The bindings that don't work |
| `IPerformanceTraces` | The open recordings and their slowest methods |
| `IAgentTools` | Tools for coding agents |
| `ILineSuggestions` | Asks Code Assist for a line, or suggests lines yourself |

## Check a package from the command line

From a clone of the repository:

```powershell
dotnet run --project tools/VsixReport -- C:\Downloads\Some.vsix
```

Give it a folder to read every package in it. `--ranking` lists what is missing, by how many packages use it. It runs none of their code.

## More

- [How the support for Visual Studio extensions is built, and what is left](vsix-support-plan.md)
