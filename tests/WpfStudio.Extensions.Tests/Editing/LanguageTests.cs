using System.Windows.Controls;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Data;
using Microsoft.VisualStudio.Text.Editor;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;
using WpfStudio.Extensibility.Languages.Regions;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Tests.Editing.Samples;
using WpfStudio.Extensions.Tests.Host;
using TextRange = System.Windows.Documents.TextRange;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// What extensions know about the code in an editor.
/// </summary>
/// <param name="ui">The UI thread.</param>
[Collection(HostCollection.Name)]
public sealed class LanguageTests(UiThread ui)
{
    [Fact]
    public Task EntriesForTheList() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("eat ap", typeof(FruitSource), typeof(FruitCommit));
        var helper = shown.Host.GetOwn<ICompletionHelper>();
        var place = new CodePlace(shown.Document.Path, 6);

        Assert.True(helper.Begins(place, 'p'));
        Assert.False(helper.Begins(new CodePlace(shown.Document.Path, 3), 't'));
        var offer = Assert.IsType<CompletionOffer>(await helper.CompleteAsync(place, 'p'));

        Assert.Equal((4, 2), (offer.Start, offer.Length));
        Assert.Equal(["apple", "apricot"], offer.Items.Select(item => item.Text));
        Assert.Equal("apple is a fruit", await offer.Items[0].DescribeAsync());
        Assert.True(offer.Items[0].IsTakenBy('.'));
        Assert.False(offer.Items[0].IsTakenBy('-'));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task TakenEntriesChangeTheText() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("eat ap", typeof(FruitSource), typeof(FruitCommit));
        var helper = shown.Host.GetOwn<ICompletionHelper>();
        var offer = Assert.IsType<CompletionOffer>(await helper.CompleteAsync(new CodePlace(shown.Document.Path, 6), null));

        var change = await offer.Items[0].AcceptAsync(4, 2, null);
        Assert.Equal(new(4, 2, "apple"), Assert.Single(change.Edits));
        Assert.False(change.HasTypedCharacter);

        // This one writes by itself.
        change = await offer.Items[1].AcceptAsync(4, 2, '.');
        Assert.Empty(change.Edits);
        Assert.True(change.HasTypedCharacter);
        Assert.Equal("eat APRICOT", shown.Editor.Text);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task ExtensionsFollowTheList() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("eat ap", typeof(FruitSource));
        shown.Editor.CaretOffset = 6;
        var broker = shown.Host.Get<ExtensionComposition>().GetService<IAsyncCompletionBroker>();
        var session = Assert.IsAssignableFrom<IAsyncCompletionSession>(
            broker.TriggerCompletion(shown.View, new CompletionTrigger(CompletionTriggerReason.Invoke, shown.View.TextSnapshot), shown.View.Caret.Position.BufferPosition, CancellationToken.None));
        var (updates, ends) = (0, 0);
        session.ItemsUpdated += (_, _) => updates++;
        session.Dismissed += (_, _) => ends++;

        // The list that opens next is the one that the extension has asked for.
        var offer = Assert.IsType<CompletionOffer>(await shown.Host.GetOwn<ICompletionHelper>().CompleteAsync(new CodePlace(shown.Document.Path, 6), null));
        Assert.Same(session, offer.Listener);
        Assert.True(broker.IsCompletionActive(shown.View));
        var list = new RecordedList(offer.Items[1]);
        offer.Listener?.OnShown(list);

        Assert.Equal(1, updates);
        Assert.Equal("apricot", session.GetComputedItems(CancellationToken.None).SelectedItem?.DisplayText);
        session.Dismiss();
        Assert.Equal((1, 1), (ends, list.Closings));
        Assert.False(broker.IsCompletionActive(shown.View));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task TextsForTheHoverCard() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("one\r\ntwo", typeof(WordHover), typeof(OlderWordHover), typeof(BadWords));

        var texts = await shown.Host.GetOwn<IHoverHelper>().DescribeAsync(new CodePlace(shown.Document.Path, 6));

        Assert.Equal(2, texts.Count);
        Assert.Contains("The line says two", texts);
        var older = Assert.Single(Assert.Single(texts.OfType<StackPanel>()).Children.OfType<TextBlock>());
        Assert.Equal("Place 6", new TextRange(older.ContentStart, older.ContentEnd).Text);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task OlderListShowsAndTakesEntries() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("b", typeof(TreeList));
        shown.Editor.CaretOffset = 1;
        var broker = shown.Host.Get<ExtensionComposition>().GetService<ICompletionBroker>();

        var session = Assert.IsAssignableFrom<ICompletionSession>(broker.TriggerCompletion(shown.View));
        Assert.True(broker.IsCompletionActive(shown.View));
        Assert.Equal("beech", session.SelectedCompletionSet.SelectionStatus.Completion.DisplayText);

        shown.Type("i");
        Assert.Equal("birch", session.SelectedCompletionSet.SelectionStatus.Completion.DisplayText);
        session.Commit();

        Assert.Equal("birch", shown.Editor.Text);
        Assert.True(session.IsDismissed);
        Assert.False(broker.IsCompletionActive(shown.View));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task ParametersShowTheBestWay() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("Add(", typeof(AddHelp));
        shown.Editor.CaretOffset = 4;
        var broker = shown.Host.Get<ExtensionComposition>().GetService<ISignatureHelpBroker>();

        var session = Assert.IsAssignableFrom<ISignatureHelpSession>(broker.TriggerSignatureHelp(shown.View));

        Assert.Equal(["Add(int a)", "Add(int a, int b)"], session.Signatures.Select(signature => signature.Content));
        Assert.Equal("Add(int a, int b)", session.SelectedSignature.Content);
        session.Dismiss();
        Assert.False(broker.IsSignatureHelpActive(shown.View));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task ActionsForTheLightBulb() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("hey\r\n", typeof(Shout));
        var helper = shown.Host.GetOwn<IActionHelper>();
        var place = new CodePlace(shown.Document.Path, 1);

        // Its source is of the kind that only says whether there is anything.
        Assert.Equal(CodeActionKind.Fix, await helper.ProbeAsync(place));
        Assert.Null(await helper.ProbeAsync(new CodePlace(shown.Document.Path, 5)));
        var action = Assert.Single(await helper.FindAsync(place));
        Assert.Equal(("Shout this line", CodeActionKind.Refactoring), (action.Title, action.Kind));
        await action.RunAsync(CancellationToken.None);

        Assert.Equal("HEY\r\n", shown.Editor.Text);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task RegionsCanBeFolded() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("a begin b end", typeof(BeginEndRegions));
        var helper = shown.Host.GetOwn<IRegionHelper>();

        // Extensions look for them in the background.
        for (var turn = 0; turn < 250 && helper.Find(shown.Document.Path).Count == 0; turn++)
        {
            await Task.Delay(20);
        }

        var region = Assert.Single(helper.Find(shown.Document.Path));
        Assert.Equal((2, 13, "begin to end", true), (region.Start, region.End, region.Title, region.IsFoldedAtStart));
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task ExtensionsComeFirstWithCommands() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("first\r\nsecond", typeof(DefinitionHandler));
        var helper = shown.Host.GetOwn<ICommandHelper>();

        shown.Editor.CaretOffset = 3;
        Assert.True(helper.TryRun(shown.Document.Path, CodeCommand.GoToDefinition));
        Assert.Equal(0, shown.Editor.CaretOffset);

        shown.Editor.CaretOffset = 9;
        Assert.False(helper.TryRun(shown.Document.Path, CodeCommand.GoToDefinition));
        Assert.False(helper.TryRun(shown.Document.Path, CodeCommand.FormatDocument));
        Assert.Equal(9, shown.Editor.CaretOffset);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task BracketsAreClosed() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowFileAsync("Notes.txt", "", typeof(RoundPair));

        shown.Type("(a");
        Assert.Equal("(a)", shown.Editor.Text);
        Assert.Equal(2, shown.Editor.CaretOffset);
        Assert.Single(shown.View.GetAdornmentLayer(PredefinedAdornmentLayers.BraceCompletion).Elements);

        // Typing the bracket that is there already goes past it.
        shown.Type(")");
        Assert.Equal("(a)", shown.Editor.Text);
        Assert.Equal(3, shown.Editor.CaretOffset);
        Assert.Empty(shown.View.GetAdornmentLayer(PredefinedAdornmentLayers.BraceCompletion).Elements);
        Assert.Empty(shown.Troubles);
    });

    [Fact]
    public Task NothingIsKnownAboutOtherFiles() => ui.RunAsync(async () =>
    {
        await using var shown = await ShownEditor.ShowAsync("a", typeof(FruitSource), typeof(WordHover), typeof(Shout));
        var place = new CodePlace(shown.Host.Workspace.PathOf("App", "Other.cs"), 0);

        Assert.Null(await shown.Host.GetOwn<ICompletionHelper>().CompleteAsync(place, null));
        Assert.Empty(await shown.Host.GetOwn<IHoverHelper>().DescribeAsync(place));
        Assert.Null(await shown.Host.GetOwn<IActionHelper>().ProbeAsync(place));
        Assert.Empty(shown.Host.GetOwn<IRegionHelper>().Find(place.Path));
        Assert.False(shown.Host.GetOwn<ICommandHelper>().TryRun(place.Path, CodeCommand.Rename));
    });
}
