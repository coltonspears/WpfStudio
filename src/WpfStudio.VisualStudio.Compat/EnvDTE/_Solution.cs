using System.Collections;

namespace EnvDTE;

/// <summary>
/// The open solution.
/// </summary>
public interface _Solution : IEnumerable
{
    DTE DTE { get; }

    DTE Parent { get; }

    int Count { get; }

    string FileName { get; }

    Properties Properties { get; }

    bool IsDirty { get; set; }

    string FullName { get; }

    bool Saved { get; set; }

    Globals Globals { get; }

    SolutionBuild SolutionBuild { get; }

    Projects Projects { get; }

    Project Item(object index);

    new IEnumerator GetEnumerator();

    void SaveAs(string FileName);

    Project AddFromFile(string FileName, bool Exclusive = false);

    Project AddFromTemplate(string FileName, string Destination, string ProjectName, bool Exclusive = false);

    void Open(string FileName);

    void Close(bool SaveFirst = false);

    void Remove(Project proj);

    bool IsOpen { get; }

    void Create(string Destination, string Name);

    ProjectItem FindProjectItem(string FileName);
}
