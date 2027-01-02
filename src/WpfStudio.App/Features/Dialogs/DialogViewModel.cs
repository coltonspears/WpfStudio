using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Dialogs;

/// <summary>
/// A question to the user, or something the user has to know before going on.
/// </summary>
public sealed partial class DialogViewModel(IClipboardService clipboard) : ObservableObject
{
    /// <summary>
    /// The heading.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The text under the heading.
    /// </summary>
    public required string Message { get; init; }

    /// <summary>
    /// The buttons, from left to right.
    /// </summary>
    public required IReadOnlyList<DialogChoice> Choices { get; init; }

    /// <summary>
    /// What shows below the text, as an extension has made it. Null for nothing.
    /// </summary>
    public object? Content { get; init; }

    /// <summary>
    /// Whether there is something below the text.
    /// </summary>
    public bool HasContent => Content is not null;

    /// <summary>
    /// What the dialog is about.
    /// </summary>
    public DialogKind Kind { get; init; }

    /// <summary>
    /// Whether the user is asked for a text.
    /// </summary>
    public bool HasInput { get; init; }

    /// <summary>
    /// The text the user is asked for.
    /// </summary>
    [ObservableProperty]
    public partial string Input { get; set; } = "";

    /// <summary>
    /// The button the user chose, or null while there is no answer.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAnswered))]
    public partial DialogChoice? Chosen { get; private set; }

    /// <summary>
    /// Whether the dialog is done.
    /// </summary>
    public bool IsAnswered => Chosen is not null;

    [RelayCommand]
    private void Choose(DialogChoice choice) => Chosen = choice;

    /// <summary>
    /// Copies what the dialog says, as Ctrl+C does in the message boxes of Windows.
    /// </summary>
    [RelayCommand]
    private void Copy() => clipboard.TrySetText(Title + Environment.NewLine + Environment.NewLine + Message);
}
