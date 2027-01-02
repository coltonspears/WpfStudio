# vs-editor-api

Microsoft's source of the Visual Studio editor: text buffers and snapshots, tags, undo, outlining, editor commands, several carets and completion. Extensions are written against these types, so WpfStudio compiles them into `WpfStudio.VisualStudio.Editor.dll`.

| | |
| --- | --- |
| From | https://github.com/microsoft/vs-editor-api, folder `src/Editor` |
| Commit | `0209a13c58194d4f2a7d03a2615ef03e857547e7` (31 August 2022, the last one; the repository is archived) |
| Licence | MIT, in [LICENSE](LICENSE). 19 files in `Core/Def/PooledObjects` and `Text/Impl/PatternMatching` come from Roslyn and say Apache 2.0 at their top; see [tools/licenses](../../tools/licenses). |
| Changes | None in the files that are here |

Left out:

- `FPF`, Mono's version of WPF's types. WpfStudio has WPF itself.
- `TextUICocoa` and `TextUICocoaUtil`, the view on macOS.
- The `AssemblyInfo` files, because everything goes into one library here.

The view for Windows (`IWpfTextView`, margins, adornment layers) was never published as source. Those types are WpfStudio's own, in `src/WpfStudio.VisualStudio.Editor`.

Don't change the files in this folder. What has to differ belongs in that project.
