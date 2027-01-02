using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// What packages ask of whoever runs them.
/// </summary>
internal interface IPackageHost
{
    System.Windows.Window OwnerWindow { get; }

    IVsWindowFrame FrameFor(Package package, WindowPane pane, int id);

    void ShowOptionsPage(Type optionsPageType);
}
