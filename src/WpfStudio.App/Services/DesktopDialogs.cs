using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using WpfStudio.App.Features.Dialogs;
using WpfStudio.Contracts;

namespace WpfStudio.App.Services;

/// <summary>
/// Synchronous by design: every dialog is modal and returns only once the user has answered, on the UI thread, which is
/// where callers must be. The tasks exist for the shared contract. Callers such as the close-and-save flow check state
/// right after the answer, so deferring through the dispatcher would let other queued work run between the two.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0030", Justification = "This class owns the dialogs and the default owner window (A8).")]
public sealed class DesktopDialogs(Func<Window?>? owner = null, IClipboardService? clipboard = null) : IFileDialogService, IUserDialogService
{
    private readonly Func<Window?> _owner = owner ?? ShownMainWindow;
    private readonly IClipboardService _clipboard = clipboard ?? ClipboardService.Shared;

    /// <inheritdoc/>
    public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            InitialDirectory = initialDirectory ?? "",
            CheckFileExists = true
        };

        return Task.FromResult(dialog.ShowDialog(_owner()) == true ? dialog.FileName : null);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<string>> OpenFilesAsync(string title, string filter, string? initialDirectory = null)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            InitialDirectory = initialDirectory ?? "",
            CheckFileExists = true,
            Multiselect = true
        };

        return Task.FromResult<IReadOnlyList<string>>(dialog.ShowDialog(_owner()) == true ? dialog.FileNames : []);
    }

    /// <inheritdoc/>
    public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            FileName = suggestedFileName ?? "",
            OverwritePrompt = true
        };

        return Task.FromResult(dialog.ShowDialog(_owner()) == true ? dialog.FileName : null);
    }

    /// <inheritdoc/>
    public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null)
    {
        var dialog = new OpenFolderDialog
        {
            Title = title,
            InitialDirectory = initialDirectory ?? ""
        };

        return Task.FromResult(dialog.ShowDialog(_owner()) == true ? dialog.FolderName : null);
    }

    /// <inheritdoc/>
    public Task<bool> ConfirmAsync(string title, string message) => AskAsync(new UserQuestion(title, message));

    /// <inheritdoc/>
    public Task<bool> AskAsync(UserQuestion question)
    {
        var dialog = new DialogViewModel(_clipboard)
        {
            Title = question.Title,
            Message = question.Message,
            Kind = question.IsDestructive ? DialogKind.Warning : DialogKind.Question,
            Choices =
            [
                new DialogChoice(question.Yes, DialogAnswer.Yes)
                {
                    IsAccented = !question.IsDestructive,
                    IsDestructive = question.IsDestructive,
                    IsDefault = !question.IsDestructive,
                    HasFocus = !question.IsDestructive
                },
                new DialogChoice(question.No, DialogAnswer.No)
                {
                    IsDefault = question.IsDestructive,
                    HasFocus = question.IsDestructive,
                    IsCancel = true
                }
            ]
        };

        return Task.FromResult(Show(dialog) == DialogAnswer.Yes);
    }

    /// <inheritdoc/>
    public Task<SaveDecision> AskSaveAsync(string documentName)
    {
        var dialog = new DialogViewModel(_clipboard)
        {
            Title = "Unsaved changes",
            Message = $"Save changes to {documentName}?",
            Choices =
            [
                new DialogChoice("Save", DialogAnswer.Yes)
                {
                    IsAccented = true,
                    IsDefault = true,
                    HasFocus = true
                },
                new DialogChoice("Don't save", DialogAnswer.No),
                new DialogChoice("Cancel", DialogAnswer.Cancel)
                {
                    IsCancel = true
                }
            ]
        };

        return Task.FromResult(Show(dialog) switch
        {
            DialogAnswer.Yes => SaveDecision.Save,
            DialogAnswer.No  => SaveDecision.Discard,
            _                => SaveDecision.Cancel
        });
    }

    /// <inheritdoc/>
    public Task ShowErrorAsync(string title, string message)
    {
        Show(new DialogViewModel(_clipboard)
        {
            Title = title,
            Message = message,
            Kind = DialogKind.Error,
            Choices =
            [
                new DialogChoice("OK", DialogAnswer.Yes)
                {
                    IsAccented = true,
                    IsDefault = true,
                    HasFocus = true,
                    IsCancel = true
                }
            ]
        });

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<string?> PromptAsync(string title, string message, string defaultValue = "")
    {
        var dialog = new DialogViewModel(_clipboard)
        {
            Title = title,
            Message = message,
            HasInput = true,
            Input = defaultValue,
            Choices =
            [
                new DialogChoice("Continue", DialogAnswer.Yes)
                {
                    IsAccented = true,
                    IsDefault = true
                },
                new DialogChoice("Cancel", DialogAnswer.Cancel)
                {
                    IsCancel = true
                }
            ]
        };

        return Task.FromResult(Show(dialog) == DialogAnswer.Yes ? dialog.Input : null);
    }

    /// <summary>
    /// Shows a dialog with buttons of its own.
    /// </summary>
    /// <param name="dialog">The dialog.</param>
    /// <returns>The chosen button, or null when the dialog was closed.</returns>
    public DialogChoice? Choose(DialogViewModel dialog)
    {
        Show(dialog);

        return dialog.Chosen;
    }

    // Before the window is shown, or after it closed, WPF rejects it as an owner.
    private static Window? ShownMainWindow() => Application.Current?.MainWindow is { } main && new WindowInteropHelper(main).Handle != 0 ? main : null;

    private DialogAnswer Show(DialogViewModel dialog)
    {
        var parent = _owner();
        var window = new DialogWindow
        {
            DataContext = dialog,
            Owner = parent,
            WindowStartupLocation = parent is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = parent is null
        };
        bool isAccepted = window.ShowDialog() == true;

        return dialog.Chosen?.Answer ?? (isAccepted ? DialogAnswer.Yes : DialogAnswer.Cancel);
    }
}
