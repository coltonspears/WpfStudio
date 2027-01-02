using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Contexts;

/// <summary>
/// Tells extensions what the window is doing, in the states that Visual Studio names. Packages that wait for a state start by it.
/// </summary>
public sealed class WindowStates : ObservableRecipient, IRecipient<IdeStateChangedMessage>
{
    /// <summary>
    /// Begins to follow the window.
    /// </summary>
    /// <param name="messenger">Tells when the window does something else.</param>
    public WindowStates(IMessenger messenger)
        : base(messenger)
    {
        Apply(new IdeState());
        IsActive = true;
    }

    /// <inheritdoc/>
    public void Receive(IdeStateChangedMessage message) => Apply(message.State);

    private static void Apply(IdeState state)
    {
        var isOpen = state.Solution is not null;
        var isReady = isOpen && !state.IsLoading;
        var isIdle = !state.IsBuilding && !state.IsDebugging;

        // What ends comes before what begins, so that no extension sees two states at once that exclude each other.
        Set(VSConstants.UICONTEXT.NoSolution_guid, !isOpen);
        Set(VSConstants.UICONTEXT.SolutionOpening_guid, isOpen && state.IsLoading);
        Set(VSConstants.UICONTEXT.SolutionBuilding_guid, state.IsBuilding);
        Set(VSConstants.UICONTEXT.Debugging_guid, state.IsDebugging);
        Set(VSConstants.UICONTEXT.DesignMode_guid, !state.IsDebugging);
        Set(VSConstants.UICONTEXT.NotBuildingAndNotDebugging_guid, isIdle);
        Set(VSConstants.UICONTEXT.SolutionExists_guid, isOpen);
        Set(VSConstants.UICONTEXT.SolutionExistsAndFullyLoaded_guid, isReady);
        Set(VSConstants.UICONTEXT.SolutionExistsAndNotBuildingAndNotDebugging_guid, isReady && isIdle);
        Set(VSConstants.UICONTEXT.SolutionHasSingleProject_guid, isReady && state.Projects.Count == 1);
        Set(VSConstants.UICONTEXT.SolutionHasMultipleProjects_guid, isReady && state.Projects.Count > 1);
        Set(VSConstants.UICONTEXT.CodeWindow_guid, state.ActiveFile is not null);
        Set(VSConstants.UICONTEXT.CSharpProject_guid, state.Projects.Any(project => project.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)));
        Set(VSConstants.UICONTEXT.FolderOpened_guid, state.Folder is not null);
        Set(VSConstants.UICONTEXT.RepositoryOpen_guid, state.Repository is not null);
        Set(VSConstants.UICONTEXT.ShellInitialized_guid, true);
    }

    private static void Set(Guid context, bool isActive) => UIContext.FromUIContextGuid(context).IsActive = isActive;
}
