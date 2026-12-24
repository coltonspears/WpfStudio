# Preview dependencies in multi-project solutions

Build the project that owns the XAML view, including its project references, before previewing custom controls. For a linked XAML file, choose its owning **Project** in the editor. That project's evaluated output assembly and restore metadata determine which libraries the preview uses.

The build can be in the project's folder or anywhere else on a local drive, such as one output folder for a whole solution. It cannot be on a network share, at the root of a drive, or in a folder that also holds the project.

The preview copies the built output into its isolated process's temporary directory. WPF control libraries often leave transitive NuGet packages out of their output directory. The designer now fills those gaps using the built `.deps.json` and the package folders in the project's evaluated `ProjectAssetsFile`. It selects the exact package versions and compatible runtime assets recorded by the build. Existing output files take precedence over package-cache copies, and compiler reference assemblies are excluded.

## HintPath and file references

Many WPF solutions reference vendor control suites and shared libraries by file, through a `<Reference>` with a `HintPath`, rather than through NuGet. Such references are often marked `<Private>false</Private>`, so the build never copies them into the output. The designer asks MSBuild which assemblies the owning project references, in the same way a build resolves them. It runs `ResolveAssemblyReferences` with the selected configuration and target framework, in one MSBuild process for the project and everything it references; nothing is compiled. The preview then stages:

- HintPath and other file references, including `Private=false` ones.
- Assemblies those references depend on that MSBuild finds beside them (for example `Vendor.Core.dll` next to `Vendor.Controls.dll`), and their satellite resource assemblies.
- The output of referenced projects, and their own HintPath references and dependencies. A referenced project with several target frameworks is resolved for the one MSBuild picks for it. `ReferenceOutputAssembly="false"` references are skipped.

Files already in the build output win over the original HintPath copy. Framework and NuGet reference assemblies are ignored, because packages come from the runtime manifest described above. Each folder a HintPath resolved from is also searched when a control loads an assembly late, such as a plugin, a design-time part or a native DLL. Rebuilding or adding a DLL in one of those folders replaces the preview process on the next render. Network-share paths are not loaded; copy those libraries to a local folder.

The view is drawn while MSBuild is asked, not after it. If the preview looked for a library it did not find, and the answer names one the build does not have, the view is drawn again by itself. A view that could not be drawn for want of a library shows its error only once the answer is there and does not help; any other error is shown at once. Libraries the answer names that no view has needed yet change nothing, until an edit or another view needs one. Resources in another language count at once, because the preview cannot tell that it missed them. Compiled previews and scenarios run the project's own code, so they wait for the answer instead of being drawn twice.

The answer is kept for every other view of the project, until a project file, an imported `.props` or `.targets` file, the restore result or one of the libraries changes. An answer is not kept when WpfStudio cannot tell which files it depends on, such as an import whose path contains a property only MSBuild knows. **Refresh** in source mode asks MSBuild again in any case. Typing never does.

If MSBuild cannot evaluate a referenced project, for example before restore, that project is asked about alone, the status bar shows the reason, and the preview continues with the references that were resolved.

Both explicit CLR namespaces and libraries that publish an XML namespace through `XmlnsDefinition` are supported on a cold source preview. For example:

```xml
xmlns:controls="clr-namespace:MyControls;assembly=MyControls"
xmlns:vendor="urn:my-controls"
```

For a URL namespace, the preview loads every library at the build output root (including staged HintPath and package libraries) that declares it with `[XmlnsDefinition]`, so the XAML reader can find its types. A namespace retired with `[XmlnsCompatibleWith]` resolves to its replacement. Copies in output subfolders, Visual Studio design-time assemblies (which reference the Visual Studio designer) and reference assemblies are never loaded, because they fail outside Visual Studio and used to stop the whole preview with a missing-file error. When MSBuild could not report the references, HintPath folders are searched for a declaring library and the diagnostics say which one was used. A namespace that the markup uses but no library declares is reported by name, and if the render still fails, the diagnostics name every assembly the loader could not find together with the folders it searched.

Recognizing these types before loading source lets the designer omit code-behind event handlers and preserve element source locations. Custom control constructors and markup extensions still execute inside the preview process.

Referenced resource dictionaries can use either form:

```xml
<ResourceDictionary Source="/MyControls;component/Themes/Colors.xaml" />
<ResourceDictionary Source="pack://application:,,,/MyControls;component/Themes/Colors.xaml" />
```

Relative (`../Themes/Colors.xaml`) and rooted (`/Themes/Colors.xaml`) sources mean what they do in the running application: a resource of the project's build. This holds for dictionaries, pictures and other files named in the view. A file that was saved after the build, or is not part of it yet, is read from the project's folder instead, so a new color shows without a rebuild. That goes for properties that take an address or a picture; a text or a `Tag` that holds a file's name stays as it is written. A dictionary read this way can use the project's own types, and does without its event handlers, like the view. In a view linked into the project from another folder, a rooted source leads to the project and a relative one to the files beside the view. The designer does not change the document to normalize a pack URI.

`x:Shared` is left out of a source preview, because WPF accepts it only in compiled XAML. Each use of such a resource then gets the same object, and the diagnostics say so.

After rebuilding a dependency, choose **Refresh**. The next render checks output files, runtime manifests, restore metadata and the selected package files, and replaces the preview process when those inputs change. Files a program writes while it runs from its output folder do not count: logs, dumps, temporary files, databases and WebView2 profiles, nor do PDB files and a library's XML documentation. The preview also starts while the program has such files open. This also happens during the next live source render. Ordinary XAML edits reuse a healthy process. Loaded libraries come from the temporary copy so project outputs and package files remain available to rebuild or restore.

If a runtime package is absent from both the output and the recorded package folders, its diagnostic names the missing dependency and expected location. Restore and rebuild the selected project, then refresh. The designer does not search arbitrary solution outputs or silently substitute another package version. The same diagnostic is shown when a library is missing from the output, the HintPath folders and the package cache. A folder listed under [Symbol directories](#symbol-directories) is searched before that diagnostic is shown.

Ordinary source previews also load the built `App.xaml` resource dictionary by default, including merged theme dictionaries. The current view remains source-loaded, while application resources come from the last build; rebuild after editing those resources. **App resources** in preview settings changes or clears that path. A library without a compiled application resource can still render its own resources. Source Windows retain their real Window ancestry for attached behaviors and relative bindings.

Application startup and dependency-injection setup are not executed. For a view whose DataContext normally comes from startup, supply [preview scenario data](xaml-preview-scenarios.md).

## Symbol directories

Some libraries are in no project file at all: a vendor suite installed outside the solution, a plugin a control loads by name, or the output of a project that this one's build does not copy. **Settings > Symbol directories** lists folders the designer searches for such assemblies. The list is saved with WpfStudio's settings and applies to every solution.

The folders are searched last, from the top of the list, and only for an assembly that the build output, the staged packages and references, and the HintPath folders do not have. A library the build provides is therefore never replaced by a copy from one of them. From a listed folder the preview loads:

- An assembly that project code, XAML or another library asks for by name, and its satellite resource assembly from a culture subfolder.
- A library that declares a URL namespace with `[XmlnsDefinition]` when no referenced library declares that namespace.
- A native DLL that a library in the preview imports.
- A dependency the build recorded that is missing from where it belongs.

Other subfolders are not searched. Up to 32 folders are used, network shares are refused as they are for HintPath folders, and a folder that does not exist is skipped until it does.

A library taken from a symbol directory is one the project would not find when it runs. Every render that uses one says so in its diagnostics, for example `Loaded Vendor.Core.dll from symbol directory C:\Libraries\Vendor`, and a render that fails for a missing assembly names the folders that were searched.

Changing the list, or rebuilding, adding or removing a DLL in a listed folder or a satellite in one of its culture subfolders, replaces the preview process on the next render. An open live preview renders again by itself; a paused one waits for **Refresh**.

The list is for the designer's preview. Completion and diagnostics in the editor still come from the project's references, so a type only a symbol directory provides can preview without being offered by completion; reference its library from the project to get both. The debugger does not use the list: it reads each PDB file from beside its assembly.

## .NET Framework projects

A build for .NET Framework previews on .NET Framework, chosen from the built assembly rather than the project file. An assembly built for x86, with Prefer32Bit (the default of a legacy WPF application) or as x86 mixed-mode code previews in a 32-bit process, and anything else in a 64-bit one. The preview's diagnostics name the runtime and bitness. Legacy and SDK-style projects both work, as do applications, whose build output is an `.exe`, and class libraries.

Project code runs in an application domain set up the way its own process would be:

- Its base directory is the copied output, so lookups relative to `AppDomain.BaseDirectory` work.
- Its configuration file is the build's `.exe.config` or `.dll.config`, so binding redirects, `appSettings` and `AppContext` switches apply.
- Assemblies bind as they do for the application: the GAC, then the output. A reference no redirect covers still gets the version in the output, as a redirect would have given it.
- `Assembly.GetEntryAssembly()` returns the project's assembly. Its `Main` and `App` are still not run.

A legacy project's build is looked for at its evaluated path, then under `bin` for the newest build of the selected configuration, because a WPF template's default Platform can name a folder its solution never builds to.

The preview's own libraries stay out of the project's way, so a project can use any version of `Newtonsoft.Json`, `System.Memory` and the like.

Known limits:

- A class library built for AnyCPU previews in a 64-bit process even when the application using it runs in 32 bits. If it needs 32-bit native libraries, preview from the application's project.
- Assemblies the build did not copy must be in the GAC, a HintPath folder or a [symbol directory](#symbol-directories). A project built against a DevExpress version that is no longer installed, with only its themes left in the GAC at the time, reports the missing theme assembly until it is rebuilt or that version is reinstalled.
- WPF on .NET Framework has no `BindingDiagnostics.BindingFailed` event, so the **Bindings** panel has the binding's status and path and the WPF trace, but not the per-failure evidence .NET provides.
- This is process isolation, not a security sandbox: constructors and converters of the project still run on your machine.

## Reproduce a real solution locally

The loaded-shell test can open an existing solution and view through the same workspace and designer commands as the app. Build WpfStudio's tests first, then set the two paths for a previously built application view:

```powershell
$env:WPFSTUDIO_TEST_PREVIEW_SOLUTION = 'C:\Work\MyApp\MyApp.slnx'
$env:WPFSTUDIO_TEST_PREVIEW_DOCUMENT = 'C:\Work\MyApp\Views\MainWindow.xaml'
try {
    dotnet test tests/WpfStudio.App.Tests/WpfStudio.App.Tests.csproj -c Release --no-build
} finally {
    Remove-Item Env:WPFSTUDIO_TEST_PREVIEW_SOLUTION, Env:WPFSTUDIO_TEST_PREVIEW_DOCUMENT
}
```

This opt-in check loads both source and compiled previews, writes diagnostics and real rendered captures under `artifacts/external-preview`, and does not edit or save the target source. Compiled mode invokes the view constructor as usual; neither mode starts the project's `App`. The shell uses an isolated temporary settings directory. `WPFSTUDIO_PREVIEW_HOST_UNDER_TEST` and `WPFSTUDIO_TEST_WORKSPACE_HOST` can point to the exact packaged host executable and workspace DLL. Captures and observations stay local unless explicitly copied into documentation.
