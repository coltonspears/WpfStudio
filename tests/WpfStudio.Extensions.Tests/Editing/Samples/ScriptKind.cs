using System.ComponentModel.Composition;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Utilities;

namespace WpfStudio.Extensions.Tests.Editing.Samples;

/// <summary>
/// The kind of files that end in ".script".
/// </summary>
internal sealed class ScriptKind
{
    /// <summary>
    /// The kind.
    /// </summary>
    [Export]
    [Name("script")]
    [BaseDefinition(CodeRemoteContentDefinition.CodeRemoteContentTypeName)]
    public ContentTypeDefinition? Kind { get; }

    /// <summary>
    /// The end of the files' names.
    /// </summary>
    [Export]
    [FileExtension(".script")]
    [ContentType("script")]
    public FileExtensionToContentTypeDefinition? Ending { get; }
}
