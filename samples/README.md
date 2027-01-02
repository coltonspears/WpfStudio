# Counter sample

Open `CounterApp/CounterApp.csproj` in WpfStudio. Build the app, open `CounterViewModel.cs`, place a breakpoint on either `Count++` line, then start debugging. Click the matching button in the sample window to inspect locals, watch `Count`, and step through the command.

Use WPF Explorer to navigate `AccentBrush` and its usages. Preview renaming the key, save the affected files, and rebuild. The sample requires only .NET 10 and CommunityToolkit.Mvvm; it does not connect to a database.

# To-do extension

`TodoExtension` is an extension for WpfStudio: a pane with the TODO comments of the open files, two commands, a settings page, a tooltip and a tool for coding agents. Build it, and `bin/Debug/net10.0-windows/TodoExtension.vsix` is ready to install with **Extensions > Manage extensions… > Installed > Install from a file…**.

Its project refers to `WpfStudio.Extensibility` in this repository. In a project of your own, use the NuGet package. [Extensions](../docs/extensions.md#write-an-extension-for-wpfstudio) explains each part.
