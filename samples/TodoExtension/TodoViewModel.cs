using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Extensibility;
using WpfStudio.Extensibility.Ide.Documents;

namespace TodoExtension;

/// <summary>
/// The pane with the comments of the open files.
/// </summary>
public sealed partial class TodoViewModel : ObservableRecipient, IRecipient<DocumentChangedMessage>, IRecipient<SettingsSavedMessage<TodoSettings>>
{
    private readonly IIdeDocuments _documents;
    private readonly ITodoFinder _finder;

    /// <summary>
    /// Finds the comments there are now, and follows the user's work from here on.
    /// </summary>
    /// <param name="documents">The open files.</param>
    /// <param name="finder">Finds the comments.</param>
    /// <param name="messenger">Tells what happens in the window.</param>
    public TodoViewModel(IIdeDocuments documents, ITodoFinder finder, IMessenger messenger)
        : base(messenger)
    {
        _documents = documents;
        _finder = finder;
        IsActive = true;
        Refresh();
    }

    /// <summary>
    /// The comments.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<Todo> Todos { get; private set; } = [];

    /// <summary>
    /// The chosen comment.
    /// </summary>
    [ObservableProperty]
    public partial Todo? Selected { get; set; }

    /// <summary>
    /// Shows a comment in the editor.
    /// </summary>
    [RelayCommand]
    private async Task OpenAsync(Todo? todo)
    {
        if (todo is not null && await _documents.OpenAsync(todo.Path) is { } document)
        {
            document.Select(todo.Start, 0);
        }
    }

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        if (message.Change is DocumentChange.Opened or DocumentChange.Edited or DocumentChange.Closed)
        {
            Refresh();
        }
    }

    /// <inheritdoc/>
    public void Receive(SettingsSavedMessage<TodoSettings> message) => Refresh();

    private void Refresh() => Todos = [.. _documents.Open.SelectMany(document => _finder.Find(document.Path, document.Text))];
}
