namespace WpfStudio.Core.ChoiceInputs;

/// <summary>The memory profiler's optional data access component (DAC), checked as it is typed or chosen.</summary>
public static class ChoiceInputRuntime
{
    /// <summary>
    /// Why the typed DAC cannot be used, as a sentence; null when it can or the box is empty (the profiler then finds the
    /// DAC itself). A path that is there but not named like a DAC is let through: <see cref="DacNameNote"/> warns about it.
    /// </summary>
    public static string? DacProblem(string? text, Func<string, bool> fileExists, Func<string, bool> folderExists)
    {
        var path = (text ?? "").Trim();
        if (path.Length == 0) return null;
        if (ChoiceInputPaths.InvalidCharacter(path) is { } bad) return $"A Windows path cannot contain {bad}.";
        if (!Path.IsPathFullyQualified(path)) return "Choose the DAC with its full path, such as C:\\dumps\\mscordaccore.dll.";
        if (fileExists(path)) return null;
        return folderExists(path) ? "This is a folder. Choose the DAC file in it."
            : "There is no file at this path. Choose the DAC that came with the dump's runtime, or empty the box to let the profiler find it.";
    }

    /// <summary>A warning for a file not named like a DAC: mscordaccore*.dll (.NET) or mscordacwks*.dll (.NET Framework).</summary>
    public static string? DacNameNote(string? text)
    {
        var path = (text ?? "").Trim();
        if (path.Length == 0) return null;
        var name = Path.GetFileName(path.Replace('\\', '/'));
        return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            && (name.StartsWith("mscordaccore", StringComparison.OrdinalIgnoreCase) || name.StartsWith("mscordacwks", StringComparison.OrdinalIgnoreCase))
            ? null : "A DAC is named mscordaccore….dll (.NET) or mscordacwks….dll (.NET Framework). Reading the heap fails with another file.";
    }

    /// <summary><see cref="DacProblem"/> against the disk, off the calling thread.</summary>
    public static Task<string?> DacProblemAsync(string? text, CancellationToken cancellationToken) =>
        Task.Run(() => DacProblem(text, File.Exists, Directory.Exists), cancellationToken);
}
