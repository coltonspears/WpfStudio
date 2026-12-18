using WpfStudio.Core.Tasks;

namespace WpfStudio.Workspace.EfMigrations;

/// <summary>
/// What every <c>dotnet ef</c> command of the migrations window names: the project that holds the migrations, the program the
/// tool starts to create the context, the context when there are several, and the build to use. <paramref name="NoBuild"/>
/// is set once the window has built that startup project and nothing it compiles has changed since, so a second command does
/// not build again.
/// </summary>
public sealed record EfMigrationsTarget(string ProjectPath, string StartupProjectPath, string? Context = null, string? Configuration = null,
    string? TargetFramework = null, bool NoBuild = false);

/// <summary>
/// One <c>dotnet</c> command of the migrations window. <paramref name="Exclusive"/> commands hold the shell's operation gate and
/// save the open documents first, as a build does; checking the tool's version does neither.
/// </summary>
public sealed record EfMigrationsCommand(string Label, string WorkingDirectory, IReadOnlyList<string> Arguments, bool Exclusive = true)
{
    /// <summary>The command as the user would type it, for the Output pane.</summary>
    public string CommandLine => EfMigrationsCommandLine.Display(Arguments);
}

/// <summary>
/// The arguments of each <c>dotnet ef</c> command, with the switches the Package Manager Console makes people type by hand.
/// Every argument is its own list entry, so paths with spaces need no quoting; <see cref="Display"/> quotes them for reading.
/// </summary>
public static class EfMigrationsCommandLine
{
    /// <summary>The name <c>database update</c> and <c>migrations script</c> give the state before the first migration.</summary>
    public const string EmptyDatabase = "0";

    /// <summary>The package id of the tool.</summary>
    public const string ToolPackage = "dotnet-ef";

    public static IReadOnlyList<string> ListContexts(EfMigrationsTarget target) => Ef(["dbcontext", "list", "--json"], target with { Context = null });

    public static IReadOnlyList<string> ListMigrations(EfMigrationsTarget target) => Ef(["migrations", "list", "--json"], target);

    /// <summary><c>migrations add</c>; <paramref name="outputDirectory"/> is relative to the project, or null for the tool's choice (beside the other migrations).</summary>
    public static IReadOnlyList<string> AddMigration(EfMigrationsTarget target, string name, string? outputDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        List<string> command = ["migrations", "add", name.Trim()];
        if (!string.IsNullOrWhiteSpace(outputDirectory)) command.AddRange(["--output-dir", outputDirectory.Trim()]);
        command.Add("--json");
        return Ef(command, target);
    }

    /// <summary><c>migrations remove</c>; <paramref name="force"/> also reverts the migration in the database when it is applied there.</summary>
    public static IReadOnlyList<string> RemoveMigration(EfMigrationsTarget target, bool force) => Ef(force ? ["migrations", "remove", "--force"] : ["migrations", "remove"], target);

    /// <summary><c>database update</c> to <paramref name="migration"/>, an id or a name, or <see cref="EmptyDatabase"/> to revert them all.</summary>
    public static IReadOnlyList<string> UpdateDatabase(EfMigrationsTarget target, string migration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(migration);
        return Ef(["database", "update", migration], target);
    }

    /// <summary>An idempotent SQL script from <paramref name="from"/> (or <see cref="EmptyDatabase"/>) to <paramref name="to"/>, written to <paramref name="outputFile"/>.</summary>
    public static IReadOnlyList<string> Script(EfMigrationsTarget target, string from, string to, string outputFile)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(from);
        ArgumentException.ThrowIfNullOrWhiteSpace(to);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputFile);
        return Ef(["migrations", "script", from, to, "--idempotent", "--output", outputFile], target);
    }

    /// <summary>Prints the tool's version; it finds a local tool from the manifest above the folder it runs in, then a global one.</summary>
    public static IReadOnlyList<string> ToolVersion() => ["ef", "--version"];

    /// <summary>Creates <c>.config/dotnet-tools.json</c> in the folder it runs in.</summary>
    public static IReadOnlyList<string> NewToolManifest() => ["new", "tool-manifest"];

    /// <summary>Installs the tool into the nearest manifest; <paramref name="version"/> such as <c>9.*</c>, or null for the newest.</summary>
    public static IReadOnlyList<string> InstallTool(string? version) =>
        string.IsNullOrWhiteSpace(version) ? ["tool", "install", ToolPackage, "--local"] : ["tool", "install", ToolPackage, "--local", "--version", version.Trim()];

    /// <summary>Installs the tools the manifest lists, when it lists the tool but the machine does not have it yet.</summary>
    public static IReadOnlyList<string> RestoreTools() => ["tool", "restore"];

    public static string Display(IReadOnlyList<string> arguments) => "dotnet " + string.Join(" ", arguments.Select(TaskCommandLine.QuoteForWindows));

    /// <summary>
    /// The switches every command shares. <c>--no-color</c> keeps colour codes out of the text that is read back and shown;
    /// the startup project is always named, because the tool's default (the folder it runs in) is rarely the right one.
    /// </summary>
    private static List<string> Ef(IReadOnlyList<string> command, EfMigrationsTarget target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target.ProjectPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(target.StartupProjectPath);
        List<string> arguments = ["ef", .. command, "--project", target.ProjectPath, "--startup-project", target.StartupProjectPath];
        if (!string.IsNullOrWhiteSpace(target.Context)) arguments.AddRange(["--context", target.Context]);
        if (!string.IsNullOrWhiteSpace(target.Configuration)) arguments.AddRange(["--configuration", target.Configuration]);
        if (!string.IsNullOrWhiteSpace(target.TargetFramework)) arguments.AddRange(["--framework", target.TargetFramework]);
        if (target.NoBuild) arguments.Add("--no-build");
        arguments.Add("--no-color");
        return arguments;
    }
}
