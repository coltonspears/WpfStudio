namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// The commands of an extension, as the code sees it that Visual Studio's build tools write. WpfStudio makes the commands from their
/// own classes, and never calls that code.
/// </summary>
public sealed class CommandSet : ExtensionPart;
