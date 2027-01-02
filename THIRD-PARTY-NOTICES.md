# Third-party components

WpfStudio itself is under the MIT license in [LICENSE](LICENSE). What is listed here keeps the license of its own authors.

WpfStudio combines the following packages. Their licenses remain with their respective authors. The publish script includes license files from the resolved NuGet packages in `licenses/` and writes the complete direct/transitive package inventory to `THIRD-PARTY-PACKAGES.json`.

| Component | Version | Project / license information |
| --- | --- | --- |
| AvalonEdit | 6.3.1.120 | [ICSharpCode/AvalonEdit](https://github.com/icsharpcode/AvalonEdit), MIT |
| AvalonDock and docking support packages | 5.0.0 | [Dirkster99/AvalonDock](https://github.com/Dirkster99/AvalonDock), Microsoft Public License (Ms-PL), as included in the package LICENSE files |
| CommunityToolkit.Mvvm | 8.4.2 | [CommunityToolkit/dotnet](https://github.com/CommunityToolkit/dotnet), MIT |
| ICSharpCode.Decompiler | 11.3.0.10298 | [icsharpcode/ILSpy](https://github.com/icsharpcode/ILSpy), MIT; decompiles framework and package types for Go to definition in the language worker |
| Microsoft.CodeAnalysis / Roslyn | 5.9.0 | [dotnet/roslyn](https://github.com/dotnet/roslyn), MIT |
| vs-editor-api | commit `0209a13c` | [microsoft/vs-editor-api](https://github.com/microsoft/vs-editor-api), MIT; source in `third_party/vs-editor-api`, compiled into `WpfStudio.VisualStudio.Editor.dll`. 19 of its files come from Roslyn and say Apache-2.0 |
| Microsoft.VisualStudio.Threading.Only | 18.7.23 | [microsoft/vs-threading](https://github.com/microsoft/vs-threading), MIT; shared with Visual Studio extensions |
| Microsoft.VisualStudio.Validation | 17.13.22 | [microsoft/vs-validation](https://github.com/microsoft/vs-validation), MIT; shared with Visual Studio extensions |
| System.ComponentModel.Composition | 10.0.12 | [dotnet/runtime](https://github.com/dotnet/runtime), MIT; puts the editor parts of extensions together |
| Microsoft.Build.Locator | 1.11.2 | [microsoft/MSBuildLocator](https://github.com/microsoft/MSBuildLocator), MIT |
| Newtonsoft.Json | 13.0.4 | [JamesNK/Newtonsoft.Json](https://github.com/JamesNK/Newtonsoft.Json), MIT; the .NET Framework preview host, language servers and Visual Studio extensions |
| PolySharp | 1.15.0 | [Sergio0694/PolySharp](https://github.com/Sergio0694/PolySharp), MIT; compile-time language support in the .NET Framework preview host |
| StreamJsonRpc | 2.26.150 | [microsoft/vs-streamjsonrpc](https://github.com/microsoft/vs-streamjsonrpc), MIT |
| System.Text.Json | 10.0.16 | [dotnet/runtime](https://github.com/dotnet/runtime), MIT; the .NET Framework preview host, where StreamJsonRpc needs it |
| Microsoft.Diagnostics.Runtime (ClrMD) | 4.1.745802 | [microsoft/clrmd](https://github.com/microsoft/clrmd), MIT; managed dump/snapshot analysis in the isolated profiling worker |
| Microsoft.Diagnostics.NETCore.Client | 0.2.750501 | [dotnet/diagnostics](https://github.com/dotnet/diagnostics), MIT; records EventPipe traces in the isolated profiling worker, and a ClrMD dependency |
| Microsoft.Diagnostics.Tracing.TraceEvent | 4.0.2 | [microsoft/perfview](https://github.com/microsoft/perfview), MIT; reads `.nettrace` recordings in the isolated profiling worker. Its package also places Microsoft's `KernelTraceControl.dll` and `msdia140.dll` beside the worker (`amd64/`, `x86/`); WpfStudio reads recordings without calling them |
| ModelContextProtocol C# SDK (ModelContextProtocol, .Core, .AspNetCore) | 2.4.1 | [modelcontextprotocol/csharp-sdk](https://github.com/modelcontextprotocol/csharp-sdk), Apache-2.0; the MCP server for coding agents |
| Microsoft.Extensions libraries | 10.0.12 and transitive versions | [dotnet/runtime](https://github.com/dotnet/runtime), MIT |
| Microsoft.Data.SqlClient | 7.1.0 | [dotnet/SqlClient](https://github.com/dotnet/SqlClient), MIT |
| Microsoft.Web.WebView2 SDK | 1.0.4191.47 | [Microsoft WebView2](https://developer.microsoft.com/microsoft-edge/webview2/), Microsoft software license terms included in the SDK package |
| ONNX Runtime | 1.30.0 | [microsoft/onnxruntime](https://github.com/microsoft/onnxruntime), MIT; runs the experimental Code Assist models. Its package's third-party notices ship in `licenses/` |
| YamlDotNet | 18.1.2 | [aaubry/YamlDotNet](https://github.com/aaubry/YamlDotNet), MIT; reads OpenAPI documents written in YAML |
| protobuf-net.Reflection and protobuf-net.Core | 3.4.52 | [protobuf-net/protobuf-net](https://github.com/protobuf-net/protobuf-net), Apache-2.0; reads `.proto` files and the descriptors gRPC server reflection returns for the API client |
| System.IO.Hashing | 10.0.12 | [dotnet/runtime](https://github.com/dotnet/runtime), MIT |
| netcoredbg | 3.2.0-1092 | [Samsung/netcoredbg](https://github.com/Samsung/netcoredbg), MIT; see [debugger notices](tools/DEBUGGER-NOTICES.md) |
| xterm.js | 6.0.0 | [xtermjs/xterm.js](https://github.com/xtermjs/xterm.js), MIT |
| xterm fit / search addons | 0.11.0 / 0.16.0 | [terminal notices](src/WpfStudio.Runtime/Assets/Terminal/THIRD-PARTY-NOTICES.md), MIT |

The studio docking templates in `src/WpfStudio.App/Resources/DockStyles.xaml` follow the structure and bindings of AvalonDock's VS2013 theme templates (Ms-PL), and `StudioDockTheme` layers them over that theme at run time. The Ctrl+F find panel template in `StudioTheme.xaml` binds to the same parts and commands as AvalonEdit's default `SearchPanel` template (MIT). The application icon and the vector glyphs in `Controls/Glyph.cs` were drawn for WpfStudio.

**Visual Studio extensions.** WpfStudio runs them against its own assemblies under the names they ask for. It contains none of Microsoft's SDK assemblies, icons or gallery data. `src/WpfStudio.VisualStudio.Compat/SOURCES.md` in the repository says where each group of names and numbers comes from. Besides Microsoft's public documentation, four MIT-licensed projects were used:

- [microsoft/vs-editor-api](https://github.com/microsoft/vs-editor-api): its source is compiled in, unchanged, and two small files of `WpfStudio.VisualStudio.Editor` are adapted from it. Its license ships as `licenses/vs-editor-api-LICENSE.txt`, and the license of the files it took from Roslyn as `licenses/Roslyn-Apache-2.0-LICENSE.txt`.
- [IridiumIO/VS-Theme-Editor](https://github.com/IridiumIO/VS-Theme-Editor): how the colors of a theme are laid out in a `.pkgdef` file. WpfStudio's reader is its own code. The license file in that repository has no name filled in, and ships as it is.
- [microsoft/theme-converter-for-vs](https://github.com/microsoft/theme-converter-for-vs): the names of Visual Studio's color categories and tokens.
- [VsixCommunity/Community.VisualStudio.VSCT](https://github.com/VsixCommunity/Community.VisualStudio.VSCT): the numbers of Visual Studio's own menus and groups, which extensions name to say where a command goes.

An extension that you install keeps its own license, which WpfStudio shows before installing it. Visual Studio is a trademark of Microsoft. WpfStudio isn't made, endorsed or supported by Microsoft.

The Code Assist models in `src/WpfStudio.CodeAssist/Models` contain no Microsoft model weights or predictions, and each folder's manifest records its provenance. They were trained on the owner's own source, and line model 3.0.0 also on three MIT-licensed projects: [dotnet/wpf](https://github.com/dotnet/wpf), [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) and [MaterialDesignInXamlToolkit](https://github.com/MaterialDesignInXAML/MaterialDesignInXamlToolkit). Their license texts are in `tools/licenses` and ship in the portable package's `licenses/`. Microsoft's IntelliCode model bundles are licensed only for its IntelliCode extensions and are not part of this project.

The terminal assets carry their original license files next to the bundled JavaScript. The downloaded debugger distribution carries its own license and notices for bundled Roslyn and .NET components. The Microsoft Edge WebView2 runtime is installed separately and is not redistributed in the portable package. The .NET SDK and SQL Server are also separate installations.

Test dependencies such as xUnit, Microsoft.NET.Test.Sdk, and coverlet are development-only and are not included in the published app. This document records component provenance; authoritative terms are the original package license files and metadata shipped with the package.
