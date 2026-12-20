namespace WpfStudio.Core.Git;

public enum GitWorktreeBranchKind { Local, Remote, New }

/// <summary>
/// What a new worktree checks out: a local branch no worktree has, a remote branch (creating the local branch that tracks it), or a
/// new branch. <paramref name="Name"/> is the local name, the remote name (<c>origin/feature/x</c>), or empty for a new branch.
/// </summary>
public sealed record GitWorktreeBranchChoice(GitWorktreeBranchKind Kind, string Name)
{
    public static GitWorktreeBranchChoice NewBranch { get; } = new(GitWorktreeBranchKind.New, "");
    /// <summary>The local branch the worktree ends up on: a remote branch's name on its remote (<c>feature/x</c> of <c>origin/feature/x</c>).</summary>
    public string LocalName => Kind == GitWorktreeBranchKind.Remote && Name.IndexOf('/', StringComparison.Ordinal) is var slash and > 0 ? Name[(slash + 1)..] : Name;

    public string Display => Kind switch
    {
        GitWorktreeBranchKind.Remote => $"{Name}  (creates {LocalName})",
        GitWorktreeBranchKind.New => "New branch…",
        _ => Name
    };

    public override string ToString() => Display;
}

/// <summary>
/// Planning a new worktree: where it goes, what can be checked out in it, what is wrong with the choices while they are made, and
/// the exact arguments for Git. Nothing here runs Git; the checks read the file system only for the chosen folder.
/// </summary>
public static class GitWorktreePlan
{
    /// <summary>What Windows does not allow in a file or folder name, refused on every system so a worktree made here can be used there.</summary>
    private const string WindowsInvalid = "<>:\"/\\|?*";

    private static readonly string[] ReservedNames = ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        "COM\u00B9", "COM\u00B2", "COM\u00B3", "LPT\u00B9", "LPT\u00B2", "LPT\u00B3"];

    /// <summary>
    /// True when Windows keeps <paramref name="name"/> for a device: its stem, the part before the first dot (trailing spaces ignored),
    /// is CON, PRN, AUX, NUL, COM1–9 or LPT1–9 (superscript 1–3 too), whatever extension follows.
    /// </summary>
    public static bool IsReservedName(string name) => ReservedNames.Contains(name.Split('.')[0].TrimEnd(' '), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Beside the repository, never in it: <c>&lt;parent&gt;/&lt;repository&gt;.worktrees/&lt;branch as a folder name&gt;</c>, so every
    /// worktree of a repository sits in one folder that no build or search of the repository walks into.
    /// </summary>
    public static string SuggestFolder(string repositoryRoot, string branch)
    {
        var root = GitWorktreePaths.Normalize(repositoryRoot);
        var parent = Path.GetDirectoryName(root);
        var name = Path.GetFileName(root);
        if (parent is null || name.Length == 0) (parent, name) = (root, "repository");
        return Path.Combine(parent, name + ".worktrees", FolderName(branch));
    }

    /// <summary>A branch name as one folder name: every character a Windows folder name cannot hold (the slash included) becomes '-'.</summary>
    public static string FolderName(string? branch)
    {
        var text = (branch ?? "").Trim();
        if (text.Length == 0) return "worktree";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = text.Select(c => c < ' ' || c == '\u007f' || WindowsInvalid.Contains(c, StringComparison.Ordinal) || invalid.Contains(c) ? '-' : c).ToArray();
        // Windows drops a trailing dot or space from a name, so a folder named so could not be found again.
        for (var i = chars.Length - 1; i >= 0 && chars[i] is '.' or ' '; i--) chars[i] = '-';
        var name = new string(chars);
        // The stem is what Windows reserves, so the mark goes right after it: "LPT1.x" becomes "LPT1-.x", not "LPT1.x-".
        if (!IsReservedName(name)) return name;
        var dot = name.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? name + "-" : name[..dot] + "-" + name[dot..];
    }

    /// <summary>
    /// What is wrong with <paramref name="folder"/> for a new worktree, in words; null when Git can create it there. It must be a full
    /// path outside the repository, not already a worktree, and missing or empty.
    /// </summary>
    public static string? FolderProblem(string? folder, string repositoryRoot, IEnumerable<GitWorktreeInfo> worktrees)
    {
        if (string.IsNullOrWhiteSpace(folder)) return "Choose a folder for the new worktree.";
        folder = folder.Trim();
        if (!Path.IsPathFullyQualified(folder)) return "Enter a full path, such as the suggested one.";
        string full;
        try
        {
            full = GitWorktreePaths.Normalize(folder);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "This is not a valid folder path.";
        }
        // Checked as typed: Windows would quietly drop a trailing dot from the full path.
        var rootLength = (Path.GetPathRoot(folder) ?? "").Length;
        foreach (var part in folder[rootLength..].Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part is "." or "..") continue;
            if (part.FirstOrDefault(c => c < ' ' || WindowsInvalid.Contains(c, StringComparison.Ordinal)) is var bad and not '\0')
                return bad < ' ' ? "A folder name cannot contain a control character." : $"A folder name cannot contain {bad}.";
            if (part[^1] is '.' or ' ') return $"A folder name cannot end with a dot or a space: \"{part}\".";
            if (IsReservedName(part)) return $"Windows keeps \"{part}\" for a device, so no folder can have that name. Choose another.";
        }
        if (GitWorktreePaths.IsInside(full, repositoryRoot)) return "This folder is inside the repository. Choose one outside it, such as the suggested one.";
        if (GitWorktreePaths.IsInside(repositoryRoot, full)) return "The repository is inside this folder. Choose a folder outside the repository.";
        if (worktrees.FirstOrDefault(worktree => GitWorktreePaths.Same(worktree.Path, full)) is { } known)
            return known.IsPrunable ? "A missing worktree is still registered at this folder. Prune missing worktrees first, or choose another folder." : "A worktree is already at this folder.";
        if (File.Exists(full)) return "A file has this name. Choose a folder.";
        try
        {
            if (Directory.Exists(full) && Directory.EnumerateFileSystemEntries(full).Any()) return "This folder exists and is not empty. Choose a new or empty folder.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "This folder cannot be read: " + exception.Message;
        }
        return null;
    }

    /// <summary>The worktree that has <paramref name="branch"/> checked out, if any: Git lets a branch be checked out in one worktree at a time.</summary>
    public static GitWorktreeInfo? CheckedOutIn(string branch, IEnumerable<GitWorktreeInfo> worktrees) =>
        worktrees.FirstOrDefault(worktree => worktree.Branch == branch);

    /// <summary>
    /// What the Branch dropdown offers: local branches no worktree has checked out, remote branches that have no local branch of their
    /// name yet, then New branch.
    /// </summary>
    public static IReadOnlyList<GitWorktreeBranchChoice> BranchChoices(IReadOnlyList<GitRefInfo> refs, IReadOnlyList<GitWorktreeInfo> worktrees)
    {
        var locals = refs.Where(r => r.IsLocal).Select(r => r.Name).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. refs.Where(r => r.IsLocal && CheckedOutIn(r.Name, worktrees) is null).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new GitWorktreeBranchChoice(GitWorktreeBranchKind.Local, r.Name)),
            .. refs.Where(r => r.IsRemote && r.Name.Contains('/', StringComparison.Ordinal) && !locals.Contains(r.RemoteBranch)).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => new GitWorktreeBranchChoice(GitWorktreeBranchKind.Remote, r.Name)),
            GitWorktreeBranchChoice.NewBranch,
        ];
    }

    /// <summary>What a new branch can start from: local branches, then remote branches.</summary>
    public static IReadOnlyList<string> StartPoints(IReadOnlyList<GitRefInfo> refs) =>
        [.. refs.Where(r => r.IsLocal).Select(r => r.Name).Order(StringComparer.OrdinalIgnoreCase),
         .. refs.Where(r => r.IsRemote).Select(r => r.Name).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>What is wrong with the branch part of the form, in words; null when Git can check it out in a new worktree.</summary>
    public static string? BranchProblem(GitWorktreeBranchChoice? choice, string? newName, string? startPoint, IReadOnlyList<GitRefInfo> refs, IReadOnlyList<GitWorktreeInfo> worktrees)
    {
        if (choice is null) return "Choose a branch.";
        var locals = refs.Where(r => r.IsLocal).Select(r => r.Name).ToList();
        switch (choice.Kind)
        {
            case GitWorktreeBranchKind.Local:
                if (CheckedOutIn(choice.Name, worktrees) is { } holder)
                    return $"{choice.Name} is already checked out in the worktree at {holder.Path}. Git allows a branch in one worktree at a time.";
                return locals.Contains(choice.Name, StringComparer.Ordinal) ? null : $"There is no local branch {choice.Name} any more. Refresh and choose again.";
            case GitWorktreeBranchKind.Remote:
                if (locals.Contains(choice.LocalName, StringComparer.Ordinal)) return $"A local branch {choice.LocalName} already exists. Choose it in the list instead.";
                return GitRefNameRules.Problem(choice.LocalName, locals);
            default:
                if (GitRefNameRules.Problem(newName?.Trim(), locals) is { } problem) return problem;
                return string.IsNullOrWhiteSpace(startPoint) ? "Choose the branch the new one starts from." : null;
        }
    }

    /// <summary>The arguments that create the worktree for a choice that <see cref="BranchProblem"/> accepts.</summary>
    public static IReadOnlyList<string> AddArguments(GitWorktreeBranchChoice choice, string folder, string? newName, string? startPoint) => choice.Kind switch
    {
        GitWorktreeBranchKind.Local => GitWorktreeArguments.AddLocal(folder, choice.Name),
        GitWorktreeBranchKind.Remote => GitWorktreeArguments.AddRemote(folder, choice.LocalName, choice.Name),
        _ => GitWorktreeArguments.AddNew(folder, (newName ?? "").Trim(), startPoint ?? "HEAD")
    };

    /// <summary>
    /// What to open for a worktree: the solution or project at the same place relative to the worktree as <paramref name="currentWorkspace"/>
    /// is to <paramref name="currentRoot"/>; else the only kind of workspace file at the worktree's top (solutions first). Null when there is none.
    /// </summary>
    public static string? WorkspaceIn(string worktreePath, string? currentWorkspace, string? currentRoot)
    {
        if (!Directory.Exists(worktreePath)) return null;
        if (currentWorkspace is { Length: > 0 } && currentRoot is { Length: > 0 } && GitWorktreePaths.IsInside(currentWorkspace, currentRoot))
        {
            var relative = Path.GetRelativePath(GitWorktreePaths.Normalize(currentRoot), GitWorktreePaths.Normalize(currentWorkspace));
            var same = Path.Combine(worktreePath, relative);
            if (File.Exists(same)) return Path.GetFullPath(same);
        }
        try
        {
            foreach (var pattern in new[] { "*.slnx", "*.sln", "*.csproj" })
                if (Directory.EnumerateFiles(worktreePath, pattern).Where(f => Path.GetExtension(f).Equals(pattern[1..], StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault() is { } file)
                    return Path.GetFullPath(file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        return null;
    }
}

/// <summary>
/// The exact Git arguments for worktree commands, as lists: never one string to be split, so a path with spaces or one starting with a
/// hyphen stays one argument. Each path follows <c>--</c>.
/// </summary>
public static class GitWorktreeArguments
{
    /// <summary><c>-z</c> needs Git 2.36; <paramref name="nul"/> false is the older form, whose reasons Git quotes.</summary>
    public static IReadOnlyList<string> List(bool nul = true) => nul ? ["worktree", "list", "--porcelain", "-z"] : ["worktree", "list", "--porcelain"];
    /// <summary>Run inside a worktree: every changed, staged or new file there.</summary>
    public static IReadOnlyList<string> Status() => ["status", "--porcelain=v1", "-z", "--untracked-files=all"];
    public static IReadOnlyList<string> AddLocal(string folder, string branch) => ["worktree", "add", "--", folder, branch];
    /// <summary>Creates the local branch <paramref name="localName"/> tracking <paramref name="remoteBranch"/> (<c>origin/x</c>) and checks it out.</summary>
    public static IReadOnlyList<string> AddRemote(string folder, string localName, string remoteBranch) => ["worktree", "add", "--track", "-b", localName, "--", folder, remoteBranch];
    public static IReadOnlyList<string> AddNew(string folder, string name, string startPoint) => ["worktree", "add", "-b", name, "--", folder, startPoint];
    /// <summary>Without <paramref name="force"/> Git refuses a worktree with changes or untracked files.</summary>
    public static IReadOnlyList<string> Remove(string path, bool force) => force ? ["worktree", "remove", "--force", "--", path] : ["worktree", "remove", "--", path];

    public static IReadOnlyList<string> Lock(string path, string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? ["worktree", "lock", "--", path] : ["worktree", "lock", "--reason", reason.Trim(), "--", path];

    public static IReadOnlyList<string> Unlock(string path) => ["worktree", "unlock", "--", path];
    /// <summary>With <paramref name="dryRun"/>, only says which missing worktrees would be forgotten.</summary>
    public static IReadOnlyList<string> Prune(bool dryRun) => dryRun ? ["worktree", "prune", "--dry-run", "--verbose"] : ["worktree", "prune", "--verbose"];
}
