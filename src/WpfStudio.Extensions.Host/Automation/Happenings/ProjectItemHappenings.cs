using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using EnvDTE;
using WpfStudio.Extensions.Host.Solutions;

namespace WpfStudio.Extensions.Host.Automation.Happenings;

/// <summary>
/// Raises the events of files that come and go in projects.
/// </summary>
internal sealed class ProjectItemHappenings : ObservableRecipient, ProjectItemsEvents, IRecipient<ProjectFilesChangedMessage>
{
    private readonly IAutomation _automation;

    /// <summary>
    /// Begins to listen.
    /// </summary>
    /// <param name="automation">The model.</param>
    /// <param name="messenger">Tells of the files.</param>
    public ProjectItemHappenings(IAutomation automation, IMessenger messenger)
        : base(messenger)
    {
        _automation = automation;
        IsActive = true;
    }

    /// <inheritdoc/>
    public event _dispProjectItemsEvents_ItemAddedEventHandler? ItemAdded;

    /// <inheritdoc/>
    public event _dispProjectItemsEvents_ItemRemovedEventHandler? ItemRemoved;

    /// <inheritdoc/>
    public event _dispProjectItemsEvents_ItemRenamedEventHandler? ItemRenamed
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public void Receive(ProjectFilesChangedMessage message)
    {
        foreach (var node in message.Removed)
        {
            ItemRemoved?.Invoke(_automation.Of(message.Project, node));
        }

        foreach (var node in message.Added)
        {
            ItemAdded?.Invoke(_automation.Of(message.Project, node));
        }
    }
}
