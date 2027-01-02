using System.Windows;
using ICSharpCode.AvalonEdit;
using WpfStudio.App.Features.Extensions.Editors.Guests;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.Shell.Tests;

public sealed class GuestListTests
{
    [Fact]
    public Task CharacterThatEndsTheListIsToldAtOnce() => UiThread.RunAsync(_ =>
    {
        var listener = new Listener();
        var editor = new TextEditor();
        var window = new Window { Content = editor, Width = 400, Height = 200, ShowActivated = false, ShowInTaskbar = false, Left = -4000 };
        window.Show();
        new GuestList(editor, new CompletionOffer(0, 0, [new Entry("count")]) { Listener = listener }, (_, _) => { }).Show();
        var wasShown = listener.IsShown;

        editor.TextArea.PerformTextInput("(");
        var isGone = !listener.IsShown;
        window.Close();

        Assert.True(wasShown);
        Assert.True(isGone);
        Assert.Equal("(", editor.Text);

        return Task.CompletedTask;
    });

    private sealed class Listener : ICompletionListener
    {
        public bool IsShown { get; private set; }

        public void OnShown(IShownCompletion list) => IsShown = true;

        public void OnGone() => IsShown = false;
    }

    private sealed class Entry(string text) : ICompletionItem
    {
        public string Text => text;

        public string FilterText => text;

        public string? Note => null;

        public string? Kind => null;

        public ContributedIcon? Icon => null;

        public bool IsPreferred => false;

        public bool IsTakenBy(char typed) => false;

        public Task<object?> DescribeAsync(CancellationToken cancellationToken = default) => Task.FromResult<object?>(null);

        public Task<CompletionChange> AcceptAsync(int start, int length, char? typed, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
