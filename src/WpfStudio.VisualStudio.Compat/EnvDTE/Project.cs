namespace EnvDTE;

/// <summary>
/// A project.
/// </summary>
public interface Project
{
    string Name { get; set; }

    string FileName { get; }

    bool IsDirty { get; set; }

    Projects Collection { get; }

    DTE DTE { get; }

    string Kind { get; }

    ProjectItems ProjectItems { get; }

    Properties Properties { get; }

    string UniqueName { get; }

    object Object { get; }

    Globals Globals { get; }

    ProjectItem ParentProjectItem { get; }

    string FullName { get; }

    bool Saved { get; set; }

    ConfigurationManager ConfigurationManager { get; }

    CodeModel CodeModel { get; }

    void SaveAs(string NewFileName);

    void Save(string FileName = "");

    void Delete();
}
