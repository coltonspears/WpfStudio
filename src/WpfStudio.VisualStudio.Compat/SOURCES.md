# Where the names and numbers come from

Visual Studio extensions are compiled against Microsoft's assemblies and ask for types by name, for services by GUID and for commands by number. To run them, WpfStudio has types of its own with the same names, GUIDs and numbers. This file says where each group of them was found.

It covers `WpfStudio.VisualStudio.Compat`, `WpfStudio.VisualStudio.Editor`, and the tables of names and numbers in `WpfStudio.Extensions` and `WpfStudio.Extensions.Host`.

## The rule

- Microsoft's SDK assemblies are never shipped, loaded or decompiled.
- A name, GUID or number comes from Microsoft's public documentation, from source under the MIT or Apache licence, or from what an extension itself asks for.
- Nothing is copied from the headers and tables of an installed Visual Studio SDK. Its licence doesn't allow passing them on.
- All code behind the names is WpfStudio's own, but for the source in `third_party/vs-editor-api`.

Keep to this when you add a type, and add its source here.

## Where the rule was broken, and what was done

While the command and menu support was written, the headers and `.vsct` files of a locally installed SDK were read. Three things came out of it:

- **GUIDs and command numbers** that had been taken from a header were removed. Those here now come from the documentation, or stand under "Not confirmed" below.
- **Member names of interfaces** were compared with the headers once, as a check. Two were wrong. `IVsUIShell2.GetGlyphChar` was removed, and `IVsShell5.IsPackageExtensionEnabled` was replaced by the documented `LoadPackageWithContext`.
- **Two tables of numbers** were first made from those files: the menus in `ShellMenus` and the pictures in `CatalogIcons`. Each number was then looked up again in a source that the rule allows. A number that isn't in one was removed. The two sections below give the details.

## Sources by group

| What | Where it is | Source |
| --- | --- | --- |
| Interfaces, classes and enumerations of `Microsoft.VisualStudio.Shell`, `.Shell.Interop`, `.OLE.Interop`, `.TextManager.Interop` | this project | Learn, .NET API browser |
| Attributes that register things, and what they write to the registry | `Shell` | Learn; [microsoft/VSSDK-Extensibility-Samples](https://github.com/microsoft/VSSDK-Extensibility-Samples), MIT |
| Automation model (`EnvDTE`, `EnvDTE80`, `EnvDTE90a`, `VSLangProj`) | `EnvDTE*`, `VSLangProj` | Learn |
| Template wizards, and the parts of a `.vstemplate` file | `TemplateWizard` | Learn |
| Newer extensibility model | `Extensibility` | Learn (view `vs-extensibility`); [microsoft/VSExtensibility](https://github.com/microsoft/VSExtensibility), MIT |
| Editor interfaces and their implementation | `third_party/vs-editor-api` | [microsoft/vs-editor-api](https://github.com/microsoft/vs-editor-api), MIT, unchanged source |
| WPF editor types that aren't in that source | `WpfStudio.VisualStudio.Editor` | Learn |
| CodeLens | `CodeLens` | Learn; the CodeLensOopSample in VSSDK-Extensibility-Samples |
| Error tables | `Tables` | Learn |
| Language server client | `LanguageServer` | Learn; [Roslyn's source](https://source.dot.net), MIT, for `code-languageserver-base`; the public Language Server Protocol |
| Command groups `VSStd97` and `VSStd2K` and their numbers | `Root` | Learn |
| Menus and groups of Visual Studio | `ShellMenus` | [VsixCommunity/Community.VisualStudio.VSCT](https://github.com/VsixCommunity/Community.VisualStudio.VSCT), MIT |
| Numbers of the image catalogue | `CatalogIcons` | Learn, the pages of `KnownImageIds` |
| Names of the image catalogue | `KnownImages.txt`, `KnownMonikers` | Learn, the page of `KnownMonikers` |
| Ids of the Light and Dark themes, and the registry name `FallbackId` | `ThemeTranslator` in `WpfStudio.App` | The `.pkgdef` files of the Blue Steel Theme Pack: three of its themes name one id as their base, five the other |
| Layout of a theme's colors in a `.pkgdef` file | `ThemeColorReader` | [IridiumIO/VS-Theme-Editor](https://github.com/IridiumIO/VS-Theme-Editor), MIT |
| Names of color categories and tokens | `Themes` | [microsoft/theme-converter-for-vs](https://github.com/microsoft/theme-converter-for-vs), MIT; Learn, "Theme color token reference" |
| Names of the newer window's colors (`SolidBackgroundFillTertiary`, `TextFillSecondary`, `EnvironmentBackground` in `ShellInternal`) | `ThemeSources` in `WpfStudio.App` | The `.pkgdef` files of the Blue Steel Theme Pack, Apache-2.0 |
| Logical views (`LOGVIEWID`) | `Root` | [dotnet/project-system](https://github.com/dotnet/project-system), MIT |
| Command set 11 (`StandardCommandSet11`) | `Root` | [dotnet/fsharp](https://github.com/dotnet/fsharp), `MenusAndCommands.vsct`, MIT |
| `GUID_TextEditorFactory` | `Root` | [microsoft/nodejstools](https://github.com/microsoft/nodejstools), `CommonConstants.cs`, Apache-2.0 |
| The UI context `RepositoryOpen` | `Root` | The `.pkgdef` file of Copy Branch Name, Apache-2.0, which starts when it becomes active |
| Name of the option behind `RawCodingConventionsSnapshotOptionId` | `CodingConventions` | Learn for its type; [madskristensen/MaxLineLength](https://github.com/madskristensen/MaxLineLength), Apache-2.0, for its name |
| Members that `IVsInfoBarUIElement` and `IVsProjectCfg` repeat from the interfaces they extend | `Shell/Interop` | What the libraries in extensions ask for |
| `HierarchyUtilities`, and the types of `Telemetry` that Learn doesn't show | `PlatformUI/Internal`, `Telemetry` | What the extensions and the libraries they bring ask for |
| Form of a compiled command table | `CommandTableReader` | Worked out from files that were compiled from `.vsct` files of our own |
| Entries in Solution Explorer: collections, patterns, search (`ISolutionSearchParameters`, `IVsSearchQuery`, `KnownRelationships`) | `PlatformUI/Internal`, `Shell` | Learn; [dotnet/roslyn](https://github.com/dotnet/roslyn) and [dotnet/project-system](https://github.com/dotnet/project-system), MIT; [WorkspaceFiles](https://github.com/madskristensen/WorkspaceFiles) and [VsixTreeViewer](https://github.com/madskristensen/VsixTreeViewer), Apache-2.0, for what Learn doesn't show, such as `KnownRelationships` |
| Brokered services (`ServiceBroker`, `ServiceMoniker`, `ServiceRpcDescriptor`, `IBrokeredServiceContainer`) | `ServiceHub`, `Shell/ServiceBroker` | Learn; [microsoft/vs-servicehub](https://github.com/microsoft/vs-servicehub), MIT |
| Brokered services of the newer model | `Extensibility` | [microsoft/VSExtensibility](https://github.com/microsoft/VSExtensibility), MIT. `ExtensionProvidedDescriptorFactory`, `CommandSet` and `CommandSetFactory`: what the code that is generated into an extension asks for |
| Settings that an extension describes in a file | `Settings/Unified` in `WpfStudio.Extensions.Host` | Learn for the types. The GUID of `SVsUnifiedSettingsManager` and the form of the file: the package of F# Interactive (Modern), MIT |
| Names of colors, brushes, fonts and styles (`EnvironmentColors`, `VsBrushes`, `VsFonts`, `VsResourceKeys`), `__VSSYSCOLOREX`, `__THEMEDCOLORTYPE` | `PlatformUI`, `Shell` | Learn. The keys as text, `VsBrush.X` and `VsFont.X`: Microsoft's user experience guidelines for Visual Studio |
| GUIDs of the color categories Environment, TreeView and Header | `PlatformUI` | The `.pkgdef` files of the Blue Steel Theme Pack, Apache-2.0 |
| `OLECMDTEXT` and how it lies in memory | `OLE` | Learn, the page of `docobj.h` |
| `__WindowFrameTypeFlags`, `IVsUIShell4` | `Shell/Interop` | Learn |
| Members of an extension pack (`Extensions.vsext`) | `PackReader` in `WpfStudio.Extensions` | The file in a pack itself |
| Name of the panel that a status bar item goes into (`StatusBarPanel`) | `ShellStatusBar.xaml` in `WpfStudio.App` | What VSClock looks for |
| TextMate grammars | `Grammars` | The public description of the format. The engine is our own. The grammars that come with VS Code were run through it as a check; none is part of this repository. |

"Learn" is <https://learn.microsoft.com/dotnet/api/?view=visualstudiosdk-2022>.

### Menus (`ShellMenus`)

Every number was compared with `VSGlobals.vsct` in the VSCT project. Fourteen weren't in it and were removed. A command that stands only in a menu that WpfStudio doesn't know goes to the Extensions menu.

### Pictures (`CatalogIcons`)

Each of the 128 numbers was read again from the page of its `KnownImageIds` field, which shows it as `public const int Save = 2664`. All of them matched. One number has no such page and was removed.

The pictures themselves belong to Microsoft and aren't here. WpfStudio shows an icon of its own that fits the name, or none. The numbers that `KnownMonikers` gives to other names are WpfStudio's own.

### Placeholders

`WpfStudio.Extensions.Host/Loading/Fillers` makes a type in memory when an extension names one that isn't here. Its name, its members and their signatures are read from the extension's own references, which say exactly that and nothing more. So it holds nothing of Microsoft's, and calling it fails with a message.

### Ids of WpfStudio's own

Some names stand for an id that no allowed source shows. They got ids of our own, with a comment beside each. An extension that uses the name works. One that has Visual Studio's number written into it finds nothing.

- The command sets 12, 14, 15 and 16. WpfStudio has none of their commands.
- `NewDocumentStateReason.Navigation`, `VsBufferEncodingPromptOnLoad_guid` and `SortedBuildOutputPane_guid`.
- The color categories ThemedDialog, CommonControls, InfoBar, ProgressBar, SearchControl, StartPage and CommonDocument: `5b0a4d3e-6a0c-4d5f-9a55-1f2f0d6c2a01` and the numbers after it. The names of the colors in them are ours as well.
- The catalogue of file icons, `5b1c6f0e-3d2a-4f7b-9c48-2e6a7d90b3c5`.
- The texts behind the keys of styles, `VsResource.X`.

## Not confirmed

The documentation leaves some values out. These were written from memory or are assumptions. An extension that depends on a wrong one would find nothing, or the wrong thing, and no test would show it.

**GUIDs and numbers**

- UI contexts, except `NoSolution`, `SolutionExists` and `RepositoryOpen`, which extensions' own `.pkgdef` files confirmed. `RepositoryOpen` had been wrong.
- Output panes; `vsViewKind*`, `vsProjectKind*`, `vsProjectItemKind*` and `vsDocumentKindText` in `EnvDTE`.
- Project kinds in `Solutions/ProjectKinds.cs`, including the two for SDK-style projects.
- `DefGuidList.guidIWpfTextViewHost`.
- The results `0x8004036C` and `0x80020003` in `ProjectObject`.
- `TextSelMode` and `READONLYSTATUS`.
- `DirectionalDropArea` but for `On`, which a compiled extension confirmed, and the values of `InputSource`.
- That `Tools.Options` takes the id of a page or its category as a GUID. F# Interactive asks so.

**Text values**

- Names of commands in `CommandNames`, and the debugger's (`Debug.BreakAll`, `Debug.Restart`, `Debug.RunToCursor`, `Debug.ToggleBreakpoint`, `Debug.DetachAll`).
- `VsColor.X` as the text behind a color's key, in line with `VsBrush.X`, and that a color's base key is its name without that prefix.
- Column names of error tables. `EntryReader` tries two spellings.
- Content types and their bases in `ContentKinds`, format names in `ThemeFormats`, classification names in `StandardClassifications`, and the order of the predefined adornment layers.
- `code-languageserver-preview`. The language id that a server gets is the name of the content type.
- `ClientContextKey.Shell.*`, `DotnetTarget.Net8` and the values of project capabilities in the newer model.
- The template parameters `$wizarddata$`, `$rootname$`, `$fileinputextension$`, `$destinationdirectory$`, `$solutiondirectory$` and `$ext_…$`.
- Item metadata of custom tools: `Generator`, `CustomToolNamespace`, `LastGenOutput`, `AutoGen`, `DesignTime`.

**Types and signatures**

- `in` and `out` in `IPersistFileFormat`, the namespace of `ISVsTextManager`, and `VsTextManagerClass`.
- `BeginQuerySaveBatch` and `EndQuerySaveBatch` on `IVsQueryEditQuerySave2`.
- `BaseCodeGenerator.GeneratorErrorCallback`, `_Solution.AddFromTemplate`, and the members of `VSLangProj.VSProjectItem`.
- The types of `IVsHierarchyItem.Children`, `ILanguageClientMetadata.ClientName`, `CodeLensDescriptorContext.ApplicableSpan` and `LanguageServerOptions.InitializationOptions`.
- Some return types in the WPF editor, such as those of `IAdornmentLayer.AddAdornment` and `IFormattedLineSource.FormatLineInVisualBuffer`.
- Parameter names of `ICodeLensCallbackService`.
- The delegate types of the project events of `SolutionEvents`, and that `EnvironmentColors.StartPageUnselectedItemBackgroundKey` names a brush.

**Meaning**

- `+` as "and" in project capabilities, and `!` as "not" in the rules of UI contexts.
- `customParams[0]` of a wizard is the path of the template. A target such as `X.xaml/X.xaml.cs` nests the second file under the first.

If you confirm one of these, take it off the list. If you find one that is wrong, correct it and say where you read the right value.
