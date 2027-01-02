using System.Windows.Interop;
using WpfStudio.App.Features.Dialogs;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.App.Features.Extensions.Ide;

/// <summary>
/// The dialogs of the window for extensions.
/// </summary>
/// <param name="dialogs">Shows dialogs.</param>
/// <param name="clipboard">The clipboard, for copying the text of a message.</param>
/// <param name="window">The window.</param>
public sealed class IdeDialogs(DesktopDialogs dialogs, IClipboardService clipboard, Lazy<MainWindow> window) : IIdeDialogs
{
    /// <inheritdoc/>
    public object? OwnerWindow => new WindowInteropHelper(window.Value).Handle != 0 ? window.Value : null;

    /// <inheritdoc/>
    public int Ask(IdeQuestion question)
    {
        var dialog = DialogOf(question);

        return dialogs.Choose(dialog) is { } chosen ? dialog.Choices.ToList().IndexOf(chosen) : -1;
    }

    /// <inheritdoc/>
    public string? AskText(IdeQuestion question, string text)
    {
        var dialog = DialogOf(question, text);

        return dialogs.Choose(dialog) is { } chosen && chosen == dialog.Choices[0] ? dialog.Input : null;
    }

    private DialogViewModel DialogOf(IdeQuestion question, string? input = null) => new(clipboard)
    {
        Title = question.Title.Length == 0 ? "Extension" : question.Title,
        Message = question.Text,
        Content = question.Content,
        Kind = KindOf(question.Kind),
        HasInput = input is not null,
        Input = input ?? "",
        Choices =
        [
            .. question.Buttons.Select((button, index) => new DialogChoice(button, DialogAnswer.Yes)
            {
                IsAccented = index == question.DefaultButton,
                IsDefault = index == question.DefaultButton,
                HasFocus = index == question.DefaultButton && input is null,
                IsCancel = index == question.Buttons.Count - 1
            })
        ]
    };

    private static DialogKind KindOf(InfoBarKind kind) => kind switch
    {
        InfoBarKind.Error       => DialogKind.Error,
        InfoBarKind.Warning     => DialogKind.Warning,
        _                       => DialogKind.Question
    };
}
