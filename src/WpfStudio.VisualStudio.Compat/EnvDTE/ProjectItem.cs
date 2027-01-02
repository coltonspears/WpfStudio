namespace EnvDTE;

/// <summary>
/// A file or folder in a project.
/// </summary>
public interface ProjectItem
{
    bool IsDirty { get; set; }

    string get_FileNames(short index);

    string Name { get; set; }

    ProjectItems Collection { get; }

    Properties Properties { get; }

    DTE DTE { get; }

    string Kind { get; }

    ProjectItems ProjectItems { get; }

    bool get_IsOpen(string ViewKind = "{FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF}");

    object Object { get; }

    bool Saved { get; set; }

    ConfigurationManager ConfigurationManager { get; }

    FileCodeModel FileCodeModel { get; }

    Document Document { get; }

    Project SubProject { get; }

    Project ContainingProject { get; }

    short FileCount { get; }

    bool SaveAs(string NewFileName);

    Window Open(string ViewKind = "{FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF}");

    void Remove();

    void ExpandView();

    void Save(string FileName = "");

    void Delete();
}
