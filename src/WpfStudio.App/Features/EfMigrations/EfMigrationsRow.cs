using System.Globalization;
using WpfStudio.Workspace.EfMigrations;

namespace WpfStudio.App.Features.EfMigrations;

/// <summary>Whether the window can run <c>dotnet ef</c>, as the last check found.</summary>
public enum EfMigrationsToolState { Unknown, Ready, Missing, NeedsRestore }

/// <summary>
/// A row of the migrations list, or the "(empty database)" row under the oldest, which stands for the state before the first
/// migration (<c>0</c> to the tool). <paramref name="Applied"/> is null when the tool could not tell.
/// </summary>
public sealed record EfMigrationsRow(string Id, string Name, bool? Applied)
{
    public const string EmptyDatabaseText = "(empty database)";

    public static EfMigrationsRow EmptyDatabase { get; } = new(EfMigrationsCommandLine.EmptyDatabase, EmptyDatabaseText, null);

    public bool IsEmptyDatabase => Id == EfMigrationsCommandLine.EmptyDatabase;
    public bool IsApplied => Applied == true;
    public bool IsPending => Applied == false;

    /// <summary>When it was created, from the timestamp the tool puts in front of the name.</summary>
    public string Created => Id.Length > 14 && DateTime.TryParseExact(Id[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var created)
        ? created.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "";

    public string State => IsEmptyDatabase ? "before the first migration" : Applied switch { true => "applied", false => "not applied", _ => "" };

    /// <summary>What the dropdowns of Script… show.</summary>
    public override string ToString() => IsEmptyDatabase ? Name : Created.Length > 0 ? $"{Name}  ({Created})" : Name;
}

/// <summary>A folder of the project that Add migration can put the new migration in; a null path lets the tool choose.</summary>
public sealed record EfMigrationsFolderChoice(string? Path, string Text)
{
    public override string ToString() => Text;
}
