namespace WpfStudio.Core.Wpf.Usage;

/// <summary>Where the script, the video, the pictures and the page about one view or control are kept.</summary>
public sealed record UsageFiles(string Directory, string Name)
{
    /// <summary>docs/controls/&lt;name&gt; beside the solution, or beside the project when no solution is open.</summary>
    public static UsageFiles For(string root, string name)
    {
        string safe = string.Concat(name.Select(character => char.IsLetterOrDigit(character) || character is '-' or '_' or '.' ? character : '-')).Trim('-', '.');
        if (safe.Length == 0) safe = "Control";
        return new(Path.Combine(root, "docs", "controls", safe), safe);
    }

    /// <summary>
    /// The files of <paramref name="owner"/>: docs/controls/&lt;name&gt;, or a folder with a longer name when a script there is about
    /// another view or control of that name.
    /// </summary>
    public static async Task<UsageFiles> FindAsync(string root, UsageOwner owner, CancellationToken cancellationToken = default)
    {
        UsageFiles files = For(root, owner.Name), own = For(root, owner.LongName);
        if (await IsAnothersAsync(files).ConfigureAwait(false)) return own;
        // The plain folder may be free again since this one got its own.
        return !File.Exists(files.Script) && File.Exists(own.Script) && !await IsAnothersAsync(own).ConfigureAwait(false) ? own : files;

        async Task<bool> IsAnothersAsync(UsageFiles candidate)
        {
            try { return await UsageScript.LoadAsync(candidate.Script, cancellationToken).ConfigureAwait(false) is { } script && !owner.Owns(script, root); }
            // Whose it is cannot be told. Whoever loads it next is told what is wrong with it.
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException) { return false; }
        }
    }

    public string Script => Path.Combine(Directory, "usage.json");
    public string Page => Path.Combine(Directory, "README.md");
    public string Video => Path.Combine(Directory, Name + ".mp4");
    public string Captions => Path.Combine(Directory, Name + ".vtt");
    public string Picture => Path.Combine(Directory, Name + ".png");
    /// <summary>What a person records by using the view, beside the video made from the script.</summary>
    public string Recording => Path.Combine(Directory, Name + "-recording.mp4");
    public string Still(int step) => Path.Combine(Directory, $"step-{step:00}.png");
}
