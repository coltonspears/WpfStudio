namespace WpfStudio.App.Features.Documents;

/// <summary>An open file's tab, whatever it opened as: an editor or a viewer.</summary>
public interface IDocumentTab
{
    /// <summary>The file's path, by which a saved layout finds the tab again.</summary>
    string ContentId { get; }
    string Title { get; }
    /// <summary>A pinned tab sits before the others, shows a pin, and stays when tabs are closed in bulk.</summary>
    bool IsPinned { get; set; }
}
