using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Resx;

namespace WpfStudio.App.Features.Resources;

/// <summary>What a .resx table needs from the rest of the application: documents, dialogs and the reviewed edits it cannot make alone.</summary>
public interface IResxTableHost
{
    IUiDispatcher Dispatcher { get; }
    IUserDialogService Dialogs { get; }
    /// <summary>The open document for <paramref name="path"/>, or null when the file is only on disk.</summary>
    DocumentState? FindDocument(string path);
    /// <summary>Paths of the documents open in the editor, so a culture file not yet saved still counts as part of its family.</summary>
    IReadOnlyList<string> OpenDocumentPaths { get; }
    /// <summary>Opens the file as a tab without switching to it, so its edit is saved, undone and reviewed like any other.</summary>
    Task<DocumentState> OpenForEditingAsync(string path);
    /// <summary>A new, unsaved document in a tab that is not switched to.</summary>
    DocumentState CreateDocument(string path, string text);
    /// <summary>Raised when tabs open or close, which can change where a family file's text comes from.</summary>
    event Action? DocumentsChanged;
    void ReportStatus(string status);
    void ReportFault(Exception fault);
    Task GuardAsync(Func<Task> action);
    Task<ResxClassInfo> DescribeClassAsync(string neutralPath, CancellationToken token);
    /// <summary>Shows the new Designer.cs (and project items) for review and applies them.</summary>
    Task CreateClassAsync(string neutralPath, bool isPublic);
    /// <summary>Renames the generated property and its C# uses through the language service, after review. False when it was not done.</summary>
    Task<bool> RenameGeneratedPropertyAsync(ResxClassInfo info, string property, string newName);
    /// <summary>Takes a culture file out of the family, asking first.</summary>
    Task RemoveLanguageAsync(ResxCultureFile file);
}
