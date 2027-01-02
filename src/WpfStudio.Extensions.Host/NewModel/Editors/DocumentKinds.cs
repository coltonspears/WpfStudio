using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Extensibility;
using Microsoft.VisualStudio.Extensibility.Editor;
using Microsoft.VisualStudio.Extensibility.LanguageServer;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensions.Host.Contexts;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Host.NewModel.Editors;

/// <summary>
/// The kinds of files, with those that extensions of the newer model add.
/// </summary>
/// <param name="workspace">Knows the folder of the solution.</param>
/// <param name="messenger">Tells of new kinds.</param>
internal sealed class DocumentKinds(IIdeWorkspace workspace, IMessenger messenger)
{
    private readonly List<DocumentTypeConfiguration> _added = [];

    /// <summary>
    /// Adds the kinds of an extension.
    /// </summary>
    /// <param name="kinds">The kinds.</param>
    public void Add(IEnumerable<DocumentTypeConfiguration> kinds)
    {
        var before = _added.Count;
        _added.AddRange(kinds);
        if (_added.Count > before)
        {
            messenger.Send(new FileTypesChangedMessage());
        }
    }

    /// <summary>
    /// The name of the kind that an extension has for a file. Null when none has one.
    /// </summary>
    /// <param name="path">The file.</param>
    public string? KindOf(string path) => Find(path)?.Name;

    /// <summary>
    /// The name of a file's kind.
    /// </summary>
    /// <param name="path">The file.</param>
    public string NameOf(string path) => Of(path).First();

    /// <summary>
    /// Whether a file is one of those that an extension names.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="filters">What the extension names. None stands for every file.</param>
    public bool Fits(string path, IReadOnlyList<DocumentFilter>? filters) => filters is null or [] || filters.Any(filter => Fits(path, filter));

    private bool Fits(string path, DocumentFilter filter)
    {
        if (filter.Pattern is { } pattern)
        {
            var folder = workspace.Solution?.Folder;

            return new FilePattern(pattern).Fits(filter.RelativePath && folder is not null ? Path.GetRelativePath(folder, path) : path);
        }

        return filter.DocumentType is { } kind && Of(path).Contains(kind.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    private IEnumerable<string> Of(string path)
    {
        var own = Find(path);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (own is not null && names.Add(own.Name))
        {
            yield return own.Name;

            var parent = own.BaseDocumentType?.ToString() ?? "";
            own = _added.FirstOrDefault(kind => kind.Name.Equals(parent, StringComparison.OrdinalIgnoreCase));
            if (own is null && parent.Length > 0)
            {
                yield return parent;
            }

            // Those of language servers are code, as all are.
            if (parent == LanguageServerProvider.LanguageServerBaseDocumentType)
            {
                yield return "code";
            }
        }

        foreach (var name in ContentKinds.Of(path))
        {
            yield return name;
        }
    }

    private DocumentTypeConfiguration? Find(string path)
    {
        var extension = Path.GetExtension(path);

        return _added.FirstOrDefault(kind => kind.FileExtensions?.Contains(extension, StringComparer.OrdinalIgnoreCase) == true);
    }
}
