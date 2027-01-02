using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility.Languages.Lenses;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// What extensions say above declarations.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class LensTests(UiThread ui)
{
    private const string Text = "class A { void Run() { } }";

    private static readonly CodeElement s_type = new(0, 26, "A", CodeElementKind.Class);
    private static readonly CodeElement s_method = new(10, 14, "A.Run", CodeElementKind.Method);

    [Fact]
    public Task BothKindsOfExtensionsAreAsked() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync(Text, typeof(LetterLens), typeof(LetterCounter), typeof(OldLens));

        var found = await shown.Host.GetOwn<ILensHelper>().FindAsync(shown.Document.Path, [s_type, s_method]);

        Assert.Empty(shown.Troubles);
        Assert.Equal(["A.Run 4 letters", "A old", "A.Run old"], found.Select(lens => $"{lens.Element.Description} {lens.Text}").OrderBy(text => text.EndsWith("old", StringComparison.Ordinal)));
        Assert.Equal("A.Run at 10", found.Single(lens => lens.Text != "old").ToolTip);
    });

    [Fact]
    public Task AClickTellsMore() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync(Text, typeof(LetterLens), typeof(LetterCounter));
        var lens = Assert.Single(await shown.Host.GetOwn<ILensHelper>().FindAsync(shown.Document.Path, [s_method]));

        var details = Assert.IsType<LensDetails>(await lens.DescribeAsync(CancellationToken.None));

        Assert.Equal([new LensColumn("Name", 0.5)], details.Columns);
        var entry = Assert.Single(details.Entries);
        Assert.Equal(["A.Run"], entry.Fields);
        Assert.Single(details.Drawings);
        Assert.NotNull(entry.Open);
        entry.Open();
        Assert.Contains("run File.SaveAll x", shown.Host.Ide.Calls);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task AnswersAreKeptUntilSomethingChanges() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync(Text, typeof(LetterLens), typeof(LetterCounter));
        var helper = shown.Host.GetOwn<ILensHelper>();
        await helper.FindAsync(shown.Document.Path, [s_method]);
        var point = LetterLens.Last ?? throw new InvalidOperationException("Nothing was made.");

        await helper.FindAsync(shown.Document.Path, [s_method]);
        Assert.Equal(1, point.Asked);

        // The code of the method is another.
        shown.Editor.Document.Insert(22, "x");
        await helper.FindAsync(shown.Document.Path, [s_method with { Length = 15 }]);
        Assert.Equal(2, point.Asked);

        List<string> changed = [];
        shown.Host.Messenger.Register<LensesChangedMessage>(this, (_, message) => changed.Add(message.Path));
        await point.InvalidateAsync();
        Assert.Equal([shown.Document.Path], changed);
        await helper.FindAsync(shown.Document.Path, [s_method with { Length = 15 }]);
        Assert.Equal(3, point.Asked);

        await helper.FindAsync(shown.Document.Path, [s_type]);
        Assert.True(point.IsGone);
    });
}
