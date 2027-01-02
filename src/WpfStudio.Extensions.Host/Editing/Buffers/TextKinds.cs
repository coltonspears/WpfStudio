using System.ComponentModel.Composition;
using System.IO;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Contexts;

namespace WpfStudio.Extensions.Host.Editing.Buffers;

/// <summary>
/// Knows of which kind the text of a file is.
/// </summary>
[Export]
internal sealed class TextKinds
{
    private readonly IContentTypeRegistryService _kinds;
    private readonly IFileExtensionRegistryService _extensions;

    /// <summary>
    /// Prepares the kinds of files.
    /// </summary>
    /// <param name="kinds">The kinds of text.</param>
    /// <param name="extensions">Which file is of which kind.</param>
    [ImportingConstructor]
    public TextKinds(IContentTypeRegistryService kinds, IFileExtensionRegistryService extensions)
    {
        _kinds = kinds;
        _extensions = extensions;

        // An extension that has a kind of its own for these files has the first say.
        foreach (var kind in ContentKinds.BuiltIn.Concat(ContentKinds.Languages))
        {
            foreach (var extension in kind.Extensions.Where(IsUnknown))
            {
                extensions.AddFileExtension(extension, kinds.GetContentType(kind.Name));
            }
        }
    }

    /// <summary>
    /// The kind of a file.
    /// </summary>
    /// <param name="path">The file.</param>
    public IContentType Of(string path)
    {
        var extension = Path.GetExtension(path);

        return IsUnknown(extension) ? _kinds.GetContentType(ContentKinds.NameOf(path)) : _extensions.GetContentTypeForExtension(extension);
    }

    /// <summary>
    /// The kind of a file, if an extension has made it known.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Its name, or null.</returns>
    public string? NewNameOf(string path)
    {
        var extension = Path.GetExtension(path);
        var name = _extensions.GetContentTypeForExtension(extension).TypeName;

        return extension.Length == 0 || IsUnknown(extension) || ContentKinds.IsKnown(name) ? null : name;
    }

    private bool IsUnknown(string extension) => ReferenceEquals(_extensions.GetContentTypeForExtension(extension), _kinds.UnknownContentType);
}
