using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.PlatformUI;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The dialog with which extensions ask for a text.
/// </summary>
/// <param name="ui">The thread of the window.</param>
[Collection(HostCollection.Name)]
public sealed class TextInputDialogTests(UiThread ui)
{
    [Fact]
    public Task TextIsCheckedOnlyOnceTheUserIsDone() => ui.RunAsync(async () =>
    {
        await using var host = await RunningHost.StartAsync();
        var asked = new List<string>();
        _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            var dialog = Application.Current.Windows.OfType<TextInputDialog>().Single();
            var accept = Below(dialog).OfType<Button>().First(button => button.IsDefault);
            Assert.Empty(asked);
            accept.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(dialog.IsVisible);
            Below(dialog).OfType<TextBox>().Single().Text = "new.txt";
            accept.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        });

        var isAccepted = TextInputDialog.Show("Rename", "New name", "old.txt", typed => IsNew(typed, asked), out var text);

        Assert.True(isAccepted);
        Assert.Equal("new.txt", text);
        Assert.Equal(["old.txt", "new.txt"], asked);
    });

    private static bool IsNew(string typed, List<string> asked)
    {
        asked.Add(typed);

        return typed != "old.txt";
    }

    private static IEnumerable<DependencyObject> Below(DependencyObject element)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            var child = VisualTreeHelper.GetChild(element, index);
            yield return child;
            foreach (var deeper in Below(child))
            {
                yield return deeper;
            }
        }
    }
}
