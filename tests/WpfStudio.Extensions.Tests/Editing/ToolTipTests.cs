using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// The tooltips of extensions.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class ToolTipTests(UiThread ui)
{
    [Fact]
    public Task DescriptionsBecomeElements() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("sky", typeof(BlueWords), typeof(BlueFormat));
        var views = shown.Host.Get<ExtensionComposition>().GetService<IViewElementFactoryService>();
        var isOpened = false;

        var panel = Assert.IsType<StackPanel>(views.CreateViewElement<UIElement>(shown.View, new ContainerElement(
            ContainerElementStyle.Stacked,
            "plain",
            new ClassifiedTextElement(new ClassifiedTextRun(BlueWords.Name, "blue"), new ClassifiedTextRun("text", "link", () => isOpened = true)))));

        Assert.Equal("plain", Assert.IsType<TextBlock>(panel.Children[0]).Text);
        var inlines = Assert.IsType<TextBlock>(panel.Children[1], exactMatch: false).Inlines.ToList();
        Assert.Equal(Colors.DodgerBlue, Assert.IsType<SolidColorBrush>(inlines[0].Foreground).Color);
        Assert.IsType<Hyperlink>(inlines[1]).DoClick();
        Assert.True(isOpened);
    });

    [Fact]
    public Task ToolTipEndsWithTheText() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one two");
        var presenter = shown.Host.Get<ExtensionComposition>().GetService<IToolTipService>().CreatePresenter(shown.View, new ToolTipParameters(trackMouse: false));
        var isDismissed = false;
        presenter.Dismissed += (_, _) => isDismissed = true;

        presenter.StartOrUpdate(shown.View.TextSnapshot.CreateTrackingSpan(4, 3, SpanTrackingMode.EdgeInclusive), ["Two"]);
        var group = ((IWpfTextView)shown.View).GetSpaceReservationManager(IntellisenseSpaceReservationManagerNames.QuickInfoSpaceReservationManagerName);
        Assert.Single(group.Agents);
        Assert.False(isDismissed);

        shown.Type("x");
        Assert.Empty(group.Agents);
        Assert.True(isDismissed);
        Assert.Empty(shown.Troubles);
    });
}
