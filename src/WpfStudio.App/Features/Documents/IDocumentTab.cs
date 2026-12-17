namespace WpfStudio.App.Features.Documents;

/// <summary>An open file's tab, whatever it opened as: an editor or a viewer.</summary>
public interface IDocumentTab
{
    /// <summary>The file's path, by which a saved layout finds the tab again.</summary>
    string ContentId { get; }
    string Title { get; }
}
