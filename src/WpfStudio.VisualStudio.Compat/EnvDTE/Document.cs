namespace EnvDTE;

/// <summary>
/// An open document.
/// </summary>
public interface Document
{
    DTE DTE { get; }

    string Kind { get; }

    Documents Collection { get; }

    Window ActiveWindow { get; }

    string FullName { get; }

    string Name { get; }

    string Path { get; }

    bool ReadOnly { get; set; }

    bool Saved { get; set; }

    Windows Windows { get; }

    ProjectItem ProjectItem { get; }

    object Selection { get; }

    string Language { get; set; }

    string ExtenderCATID { get; }

    void Activate();

    void Close(vsSaveChanges Save = vsSaveChanges.vsSaveChangesPrompt);

    Window NewWindow();

    bool Redo();

    bool Undo();

    vsSaveStatus Save(string FileName = "");

    object Object(string ModelKind = "");

    void PrintOut();
}
