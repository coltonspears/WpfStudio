using System.Windows;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Theming;
using WpfStudio.Extensions.Tests.Menus;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The window's own service, which extensions ask for menus, colours and the list of windows.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class UiShellTests(UiThread ui)
{
    private const int CommandOfTheSample = 0x0100;

    [Theory]
    [InlineData(__WindowFrameTypeFlags.WINDOWFRAMETYPE_Document, "A.cs")]
    [InlineData(__WindowFrameTypeFlags.WINDOWFRAMETYPE_Tool, "Sample window")]
    [InlineData(__WindowFrameTypeFlags.WINDOWFRAMETYPE_All, "A.cs, Sample window")]
    public Task WindowsAreListedByTheirKind(__WindowFrameTypeFlags kind, string expected) => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Workspace.Show("A.cs");
        await ((IIdeDocuments)host.Workspace).OpenAsync(host.Workspace.PathOf("App", "A.cs"));
        var pane = host.Get<IContributionRegistry>().Panes.Single();
        await pane.Handler.CreateAsync(pane);

        ErrorHandler.ThrowOnFailure(host.Service<SVsUIShell, IVsUIShell4>().GetWindowEnum((uint)kind, out var windows));

        Assert.Equal(expected, string.Join(", ", TitlesOf(windows)));
    });

    [Fact]
    public Task ColourIsFoundByItsNumber() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        host.Get<ThemeResources>().Attach(Application.Current);
        try
        {
            var shell = host.Service<SVsUIShell, IVsUIShell2>();

            Assert.Equal(VSConstants.S_OK, shell.GetVSSysColorEx((int)__VSSYSCOLOREX.VSCOLOR_TOOLWINDOW_BACKGROUND, out var background));
            Assert.Equal(VSConstants.S_OK, shell.GetVSSysColorEx((int)__VSSYSCOLOREX.VSCOLOR_TOOLWINDOW_TEXT, out var text));

            // Windows has blue in front.
            Assert.Equal((0x665544U, 0x332211U), (background, text));
        }
        finally
        {
            var used = Application.Current.Resources.MergedDictionaries;
            used.RemoveAt(used.Count - 1);
        }
    });

    [Fact]
    public Task UnknownColourIsRefused() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();

        Assert.Equal(VSConstants.E_INVALIDARG, host.Service<SVsUIShell, IVsUIShell2>().GetVSSysColorEx(-9999, out _));
    });

    [Fact]
    public Task MenuAsksTheWindowThatOpenedItOnlyWhileItIsOpen() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var owner = new MenuOwner
        {
            Commands =
            {
                [CommandOfTheSample] = OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED | OLECMDF.OLECMDF_LATCHED
            }
        };
        var wasChecked = false;
        host.Ide.WhileMenuIsOpen = () =>
        {
            host.Command.Refresh();
            wasChecked = host.Command.IsChecked;
        };

        Assert.Equal(VSConstants.S_OK, Show(host, owner));
        host.Command.Refresh();

        Assert.True(wasChecked);
        Assert.False(host.Command.IsChecked && host.Command.IsVisible);
    });

    [Fact]
    public Task CommandChosenInTheMenuGoesToItsWindow() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var owner = new MenuOwner
        {
            Commands =
            {
                [CommandOfTheSample] = OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED
            }
        };
        var running = Task.CompletedTask;
        host.Ide.WhileMenuIsOpen = () => running = host.Command.RunAsync();

        Show(host, owner);
        await running;

        Assert.Equal([CommandOfTheSample], owner.Ran);
        Assert.Null(host.Package.Package);
    });

    private static int Show(RunningHost host, MenuOwner owner)
    {
        var set = new Guid("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

        return host.Service<SVsUIShell, IVsUIShell>().ShowContextMenu(0, ref set, 1, [new POINTS { x = 3, y = 4 }], owner);
    }

    private static List<string> TitlesOf(IEnumWindowFrames windows)
    {
        var titles = new List<string>();
        var next = new IVsWindowFrame[1];
        while (windows.Next(1, next, out var count) == VSConstants.S_OK && count == 1)
        {
            ErrorHandler.ThrowOnFailure(next[0].GetProperty((int)__VSFPROPID.VSFPROPID_Caption, out var title));
            titles.Add($"{title}");
        }

        return titles;
    }
}
