using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Extensions that are added while editors are open.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class LateExtensionTests(UiThread ui)
{
    [Fact]
    public Task OpenEditorsGetTheExtension() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowQuietAsync("text");
        Assert.Null(shown.Session);

        await shown.Host.InstallAsync("SampleEditor.vsix", SampleExtension.WriteEditor);
        await shown.WaitForSessionAsync();

        var mark = Assert.Single(shown.View.GetAdornmentLayer("CornerMarks").Elements).Adornment;
        Assert.Equal(shown.View.ViewportRight - 40, System.Windows.Controls.Canvas.GetLeft(mark));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task PartsInUseStayAsTheyAre() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("text");
        var late = new List<string>();
        shown.Host.Messenger.Register<List<string>, PartsLateMessage>(late, (names, message) => names.Add(message.Extension));

        await shown.Host.InstallAsync("SampleEditor.vsix", SampleExtension.WriteEditor);

        Assert.Equal(["Sample Editor"], late);
        Assert.Throws<ArgumentOutOfRangeException>(() => shown.View.GetAdornmentLayer("CornerMarks"));
        Assert.Empty(shown.Troubles);
    });
}
