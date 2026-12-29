namespace WpfStudio.App.Features.Documents;

/// <summary>An open file's tab, whatever it opened as: an editor or a viewer.</summary>
public interface IDocumentTab
{
    /// <summary>The file's path, by which a saved layout finds the tab again.</summary>
    string ContentId { get; }
    string Title { get; }
    /// <summary>A pinned tab sits before the others, shows a pin, and stays when tabs are closed in bulk.</summary>
    bool IsPinned { get; set; }
    /// <summary>A preview tab, with its title in italics, is there for a look: the next file to be previewed takes its place. Editing or pinning it, or opening its file, keeps it.</summary>
    bool IsPreview { get; set; }
}
