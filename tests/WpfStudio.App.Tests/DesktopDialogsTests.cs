using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using WpfStudio.App.Features.Dialogs;
using WpfStudio.App.Services;
using WpfStudio.Contracts;

namespace WpfStudio.App.Tests;

public sealed class DesktopDialogsTests
{
    private static readonly UserQuestion EndSessions = new("End agent sessions?", "1 agent session is running.")
    {
        Yes = "End session",
        No = "Keep working",
        IsDestructive = true
    };

    [Theory]
    [InlineData("End session", true)]
    [InlineData("Keep working", false)]
    public Task AskReturnsWhatTheChosenButtonStandsFor(string button, bool isAgreed) => WpfTest.RunAsync(() =>
    {
        bool answer = Show(dialogs => dialogs.AskAsync(EndSessions), window => Choose(window, button));

        Assert.Equal(isAgreed, answer);
    });

    [Fact]
    public Task AskTakesAClosedDialogAsANo() => WpfTest.RunAsync(() =>
    {
        bool answer = Show(dialogs => dialogs.AskAsync(EndSessions), window => window.Close());

        Assert.False(answer);
    });

    [Theory]
    [InlineData(true, "Keep working")]
    [InlineData(false, "End session")]
    public Task EnterNeverLosesAnything(bool isDestructive, string enters) => WpfTest.RunAsync(() =>
    {
        string? defaultButton = null;

        Show(dialogs => dialogs.AskAsync(EndSessions with { IsDestructive = isDestructive }), window =>
        {
            defaultButton = DialogOf(window).Choices.Single(choice => choice.IsDefault).Label;
            window.Close();
        });

        Assert.Equal(enters, defaultButton);
    });

    [Theory]
    [InlineData("Save", SaveDecision.Save)]
    [InlineData("Don't save", SaveDecision.Discard)]
    [InlineData("Cancel", SaveDecision.Cancel)]
    public Task AskSaveHasAButtonForEachDecision(string button, SaveDecision decision) => WpfTest.RunAsync(() =>
    {
        var answer = Show(dialogs => dialogs.AskSaveAsync("Order.cs"), window => Choose(window, button));

        Assert.Equal(decision, answer);
    });

    [Theory]
    [InlineData("Continue", "Renamed")]
    [InlineData("Cancel", null)]
    public Task PromptReturnsTheTextUnlessItIsCancelled(string button, string? text) => WpfTest.RunAsync(() =>
    {
        string? answer = Show(dialogs => dialogs.PromptAsync("Rename", "New name:", "Old"), window =>
        {
            Assert.Equal("Old", DialogOf(window).Input);
            DialogOf(window).Input = "Renamed";
            Choose(window, button);
        });

        Assert.Equal(text, answer);
    });

    [Fact]
    public Task APromptStartsInItsTextBoxWithTheTextSelected() => WpfTest.RunAsync(() =>
    {
        object? focused = null;

        Show(dialogs => dialogs.PromptAsync("Rename", "New name:", "Old"), window =>
        {
            focused = FocusManager.GetFocusedElement(window);
            window.Close();
        });

        Assert.Equal("Old", Assert.IsType<TextBox>(focused).SelectedText);
    });

    [Fact]
    public Task AQuestionStartsOnItsDefaultButton() => WpfTest.RunAsync(() =>
    {
        object? focused = null;

        Show(dialogs => dialogs.AskAsync(EndSessions), window =>
        {
            focused = FocusManager.GetFocusedElement(window);
            window.Close();
        });

        Assert.Equal("Keep working", Assert.IsType<Button>(focused).Content);
    });

    [Fact]
    public Task AnErrorCanBeCopied() => WpfTest.RunAsync(() =>
    {
        var clipboard = new FakeClipboard();

        Show(async dialogs =>
        {
            await dialogs.ShowErrorAsync("Save failed", "The disk is full.");
            return true;
        }, window =>
        {
            DialogOf(window).CopyCommand.Execute(null);
            Choose(window, "OK");
        }, clipboard);

        Assert.Equal("Save failed" + Environment.NewLine + Environment.NewLine + "The disk is full.", clipboard.Text);
    });

    private static T Show<T>(Func<DesktopDialogs, Task<T>> ask, Action<DialogWindow> answer, IClipboardService? clipboard = null)
    {
        AnswerWhenShown(answer);

        return ask(new DesktopDialogs(() => null, clipboard)).GetAwaiter().GetResult();
    }

    private static void AnswerWhenShown(Action<DialogWindow> answer) => _ = Dispatcher.CurrentDispatcher.BeginInvoke(() =>
    {
        // The sources of every thread are listed, so there can be a window of another test.
        var window = PresentationSource.CurrentSources
            .OfType<HwndSource>()
            .Where(source => source.CheckAccess())
            .Select(source => source.RootVisual)
            .OfType<DialogWindow>()
            .FirstOrDefault(shown => shown.IsLoaded);
        if (window is null)
        {
            AnswerWhenShown(answer);

            return;
        }

        answer(window);
    }, DispatcherPriority.ContextIdle);

    private static DialogViewModel DialogOf(DialogWindow window) => (DialogViewModel)window.DataContext;

    private static void Choose(DialogWindow window, string button)
    {
        var dialog = DialogOf(window);
        dialog.ChooseCommand.Execute(dialog.Choices.Single(choice => choice.Label == button));
    }

    private sealed class FakeClipboard : IClipboardService
    {
        public string? Text { get; private set; }

        public string? TryGetText() => Text;

        public bool TrySetText(string text)
        {
            Text = text;

            return true;
        }
    }
}
