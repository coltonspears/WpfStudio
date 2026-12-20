using System.IO;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Text;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// The status bar's encoding and line ending pickers for the active document. Reopening reads the file again through
/// the document store; saving goes through the one save path, with the chosen encoding set on the document first.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>Reads the active file again as <paramref name="choice"/>, asking first when that would discard unsaved changes.</summary>
    [RelayCommand]
    private Task ReopenWithEncodingAsync(TextEncodingChoice? choice) => GuardAsync(async () =>
    {
        if (choice is null || ActiveDocument is not { } editor) return;
        var state = editor.State;
        if (state.DiskHash is null || !File.Exists(state.Path))
        {
            Status = $"{state.Name} is not saved yet, so there is nothing to read again. Use Save with encoding instead.";
            return;
        }
        if (state.IsDirty && !await _dialogs.ConfirmAsync("Reopen with encoding", $"Discard the unsaved changes to {state.Name} and read it again as {choice.Label}?")) return;
        var fits = await _store.ReopenAsync(state, choice.Encoding);
        ExternalChanges.Forget(editor);
        editor.RefreshLineEndings();
        Status = fits ? $"Reopened {state.Name} as {choice.Label}"
            : $"Reopened {state.Name} as {choice.Label}, but some of its bytes are not valid {choice.Label} and show as \uFFFD. Saving would write those; reopen it in another encoding to keep the original bytes.";
    });

    /// <summary>Saves the active file in <paramref name="choice"/>; it stays in that encoding while it is open, whatever the <c>.editorconfig</c> charset says.</summary>
    [RelayCommand]
    private Task SaveWithEncodingAsync(TextEncodingChoice? choice) => GuardAsync(async () =>
    {
        if (choice is null || ActiveDocument is not { IsReadOnly: false } editor) return;
        var state = editor.State;
        var (encodingBefore, chosenBefore, hashBefore) = (state.Encoding, state.EncodingChosen, state.DiskHash);
        state.Encoding = choice.Encoding;
        state.EncodingChosen = true;
        // The save keeps the encoding it was given when it does not write, so a save that did not happen is undone here: one
        // that was declined, and one that threw (overwriting an outside change can still fail to write).
        var written = false;
        try
        {
            written = await SaveDocumentAsync(editor) || (state.DiskHash is not null && state.DiskHash != hashBefore);
        }
        finally
        {
            if (!written)
            {
                state.Encoding = encodingBefore;
                state.EncodingChosen = chosenBefore;
            }
        }
        if (!written) return;
        // A code page that cannot hold the text gives way to UTF-8 with BOM rather than write "?" for those characters.
        Status = TextEncodings.Same(state.Encoding, choice.Encoding) ? $"Saved {state.Name} as {choice.Label}"
            : $"{state.Name} has characters {choice.Label} cannot store, so it was saved as {TextEncodings.Label(state.Encoding)} instead.";
    });

    /// <summary>The command palette's line ending conversion for the active document.</summary>
    [RelayCommand]
    private void ConvertActiveLineEndings(string? newLine)
    {
        if (ActiveDocument is not { } editor)
        {
            Status = "Open a file to convert its line endings.";
            return;
        }
        if (editor.IsReadOnly)
        {
            Status = $"{editor.State.Name} is read-only.";
            return;
        }
        editor.ConvertLineEndingsCommand.Execute(newLine);
        Status = $"Line endings in {editor.State.Name} are now {(newLine == "\n" ? "LF" : "CRLF")}";
    }
}
