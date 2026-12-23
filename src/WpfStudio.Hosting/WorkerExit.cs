namespace WpfStudio.Hosting;

/// <summary>Puts the way a worker process ended into words.</summary>
public static class WorkerExit
{
    // What .NET says of every access violation. It reads as a diagnosis of the reader's memory, and is neither that nor any help.
    private const string RuntimeAccessViolation = "Attempted to read or write protected memory. This is often an indication that other memory is corrupt.";
    private const string AccessViolation = "Native code in this process used memory it may not (access violation), which ended the process.";

    /// <summary>One line of a worker's stderr as it is shown: the runtime's words for an access violation are replaced by what happened.</summary>
    public static string Reword(string line) => line.Replace(RuntimeAccessViolation, AccessViolation, StringComparison.Ordinal);

    /// <summary>What <paramref name="exitCode"/> means, for the codes Windows and .NET end a process with; null for a program's own.</summary>
    public static string? Meaning(int exitCode) => unchecked((uint)exitCode) switch
    {
        0xC0000005 => "native code in it used memory it may not (access violation)",
        0xC0000374 => "native code in it damaged its own heap",
        0xC0000409 => "it ended itself on a fault it could not recover from",
        0xC00000FD => "it ran out of stack",
        0xC0000022 => "Windows denied it access to something it needs to start",
        0xC0000135 or 0xC0000139 or 0xC000007B => "a library it needs is missing or does not fit",
        0xC0000142 => "a library it needs failed to start",
        0xC000013A => "it was interrupted",
        0xE0434352 => "a .NET exception nobody caught",
        0x80008083 or 0x80008096 => "the .NET runtime it needs is not installed",
        _ => null
    };

    /// <summary>"exited with code 7", and for a crash also what the code means.</summary>
    public static string Describe(int exitCode) => Meaning(exitCode) is { } meaning
        ? $"exited with code 0x{unchecked((uint)exitCode):X8}: {meaning}"
        : $"exited with code {exitCode}";
}
