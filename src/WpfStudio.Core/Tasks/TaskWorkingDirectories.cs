namespace WpfStudio.Core.Tasks;

/// <summary>The folders a task's working folder is usually one of, for the New task form to offer beside free text.</summary>
public static class TaskWorkingDirectories
{
    /// <summary>
    /// The variables that stand for a folder, then each project's folder written from <c>${workspaceFolder}</c> with forward
    /// slashes, so that the saved task also runs in another clone of the repository. A project outside the workspace folder
    /// has no such form and is left to typing.
    /// </summary>
    public static IReadOnlyList<string> Choices(string? workspaceFolder, IEnumerable<string> projectDirectories)
    {
        var choices = new List<string> { "${workspaceFolder}", "${projectDir}", "${fileDirname}" };
        if (string.IsNullOrWhiteSpace(workspaceFolder)) return choices;
        var relatives = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string directory in projectDirectories)
        {
            if (string.IsNullOrWhiteSpace(directory)) continue;
            string relative = Path.GetRelativePath(workspaceFolder, directory).Replace('\\', '/');
            if (relative is "." or "" || Path.IsPathRooted(relative) || relative.Split('/').Contains("..")) continue;
            relatives.Add(relative);
        }
        choices.AddRange(relatives.Select(relative => "${workspaceFolder}/" + relative));
        return choices;
    }
}
