using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WpfStudio.Workspace.EfMigrations;

/// <summary>A context <c>dbcontext list</c> found. <paramref name="SafeName"/> is what <c>--context</c> takes: the short name unless two share it.</summary>
public sealed record EfMigrationsContext(string Name, string FullName, string SafeName);

/// <summary>
/// A migration <c>migrations list</c> found. <paramref name="Applied"/> is null when the tool could not reach the database,
/// or is a version that does not say.
/// </summary>
public sealed record EfMigrationsMigration(string Id, string Name, bool? Applied);

/// <summary>The files <c>migrations add --json</c> wrote, as full paths.</summary>
public sealed record EfMigrationsAddedFiles(string? MigrationFile, string? MetadataFile, string? SnapshotFile);

/// <summary>
/// Reads what <c>dotnet ef</c> prints. The tool writes progress text ("Build started...", warnings) before the JSON it was asked
/// for, and its errors as plain text at the end, so the JSON is looked for where a line starts with it, and an error is turned
/// into one sentence that says what to do.
/// </summary>
public static partial class EfMigrationsOutput
{
    /// <summary>The contexts, in the tool's order; null when the output holds no list of them.</summary>
    public static IReadOnlyList<EfMigrationsContext>? ReadContexts(string output)
    {
        using var json = FindJson(output, JsonValueKind.Array);
        if (json is null) return null;
        var contexts = new List<EfMigrationsContext>();
        foreach (var item in json.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var fullName = Text(item, "fullName");
            var name = Text(item, "name") ?? (fullName is null ? null : fullName[(fullName.LastIndexOf('.') + 1)..]);
            if (string.IsNullOrWhiteSpace(name)) continue;
            contexts.Add(new(name, fullName ?? name, Text(item, "safeName") ?? name));
        }
        return contexts;
    }

    /// <summary>The migrations, oldest first as the tool lists them; null when the output holds no list of them.</summary>
    public static IReadOnlyList<EfMigrationsMigration>? ReadMigrations(string output)
    {
        using var json = FindJson(output, JsonValueKind.Array);
        if (json is null) return null;
        var migrations = new List<EfMigrationsMigration>();
        foreach (var item in json.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || Text(item, "id") is not { Length: > 0 } id) continue;
            // An id is a timestamp, an underscore and the name; older tools print only the id.
            var name = Text(item, "name") ?? (id.IndexOf('_') is var underscore and >= 0 ? id[(underscore + 1)..] : id);
            bool? applied = item.TryGetProperty("applied", out var value) ? value.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null } : null;
            migrations.Add(new(id, name, applied));
        }
        return migrations;
    }

    /// <summary>The files <c>migrations add --json</c> reports; null when the output holds no such object.</summary>
    public static EfMigrationsAddedFiles? ReadAddedFiles(string output)
    {
        using var json = FindJson(output, JsonValueKind.Object);
        if (json is null) return null;
        var root = json.RootElement;
        return new(Text(root, "migrationFile"), Text(root, "metadataFile"), Text(root, "snapshotFile"));
    }

    /// <summary>The version <c>dotnet ef --version</c> prints under its title, such as <c>9.0.1</c>; null when there is none.</summary>
    public static string? ReadToolVersion(string output) =>
        Lines(output).Select(line => line.Trim()).LastOrDefault(line => VersionLine().IsMatch(line));

    /// <summary>The major version of a NuGet version such as <c>9.0.1</c> or <c>10.0.0-rc.2</c>.</summary>
    public static int? MajorVersion(string? version) =>
        version is not null && LeadingNumber().Match(version.Trim()) is { Success: true } match && int.TryParse(match.Value, out var major) ? major : null;

    /// <summary>
    /// Why the applied state is missing from a migrations list: the tool's warning that it could not reach the database, without
    /// its boilerplate. Null when it reached the database.
    /// </summary>
    public static string? ConnectionProblem(string output)
    {
        foreach (var line in Lines(output))
        {
            var index = line.IndexOf("error occurred while accessing the database", StringComparison.OrdinalIgnoreCase);
            if (index < 0) continue;
            var reason = line.IndexOf("Error:", index, StringComparison.Ordinal) is var at and >= 0 ? line[(at + "Error:".Length)..].Trim() : "";
            return reason.Length > 0 ? reason : "the tool could not connect to it.";
        }
        return null;
    }

    /// <summary>The output says the <c>dotnet ef</c> command does not exist on this machine, locally or globally.</summary>
    public static bool IsToolMissing(string output) =>
        Contains(output, "Could not execute because the specified command or file was not found") || Contains(output, "dotnet-ef does not exist")
        || Contains(output, "No executable found matching command \"dotnet-ef\"");

    /// <summary>The solution's tool manifest lists the tool, but it has not been restored on this machine yet.</summary>
    public static bool NeedsToolRestore(string output) => Contains(output, "dotnet tool restore");

    /// <summary>
    /// One sentence that says what went wrong and what to do, for the window; the whole output goes to the Output pane. Known
    /// errors get advice in the window's words; any other gives the tool's own message, cut to its first sentence.
    /// </summary>
    public static string Explain(string output, int exitCode)
    {
        if (IsToolMissing(output)) return "The dotnet ef tool is not installed for this solution: install it as a local tool.";
        if (NeedsToolRestore(output)) return "The solution's tool manifest lists dotnet-ef, but it is not restored on this machine: restore the local tools.";
        if (Contains(output, "Build failed")) return "The build failed: fix its errors and try again.";
        // The package's name alone also appears in stack traces (Microsoft.EntityFrameworkCore.Design.Internal…).
        if (Contains(output, "reference Microsoft.EntityFrameworkCore.Design"))
            return "The startup project does not reference Microsoft.EntityFrameworkCore.Design: add that package to it, or choose another startup project.";
        if (Contains(output, "More than one DbContext")) return "The project has more than one context: choose one under Context.";
        if (Contains(output, "No DbContext was found")) return "The project has no context: add a class that derives from DbContext, then refresh.";
        if (Contains(output, "Unable to create a 'DbContext'") || Contains(output, "Unable to create an object of type"))
            return "The tool could not create the context: register it with AddDbContext in the startup project, or add an IDesignTimeDbContextFactory.";
        if (Contains(output, "has already been applied to the database"))
            return "The last migration is applied to the database: update the database to the one before it first, or tick \"Also revert it in the database\".";
        if (Contains(output, "is used by an existing migration")) return "A migration with that name exists already: choose another name.";
        if (Contains(output, "multiple frameworks") || Contains(output, "multiple target frameworks"))
            return "The startup project has several target frameworks: choose one under Target framework.";
        if (Contains(output, "No project was found") || Contains(output, "Unable to retrieve project metadata"))
            return "The tool could not read the project: check that it builds with dotnet build.";
        if (LastMessage(output) is { } message) return FirstSentence(message);
        return $"The tool stopped without saying why (exit code {exitCode}).";
    }

    /// <summary>The last line that reads as a message: not a stack frame, not the tool's progress lines.</summary>
    private static string? LastMessage(string output) => Lines(output).Select(line => line.Trim()).LastOrDefault(line =>
        line.Length > 0 && !line.StartsWith("at ", StringComparison.Ordinal) && !line.StartsWith("---", StringComparison.Ordinal)
        && !line.StartsWith("Build started", StringComparison.OrdinalIgnoreCase) && !line.StartsWith("Build succeeded", StringComparison.OrdinalIgnoreCase));

    private static string FirstSentence(string message)
    {
        // A period that ends a sentence is followed by a space and a capital; one inside a name (Microsoft.EntityFrameworkCore) is not.
        var end = SentenceEnd().Match(message);
        var sentence = end.Success ? message[..(end.Index + 1)] : message;
        if (sentence.Length > 300) sentence = sentence[..297] + "…";
        return sentence.EndsWith('.') || sentence.EndsWith('…') ? sentence : sentence + ".";
    }

    /// <summary>
    /// The first JSON value of <paramref name="kind"/> that starts a line, read up to its end: text before it (the build) and
    /// after it is ignored. A line that only looks like JSON (a message starting with a bracket) is skipped.
    /// </summary>
    internal static JsonDocument? FindJson(string output, JsonValueKind kind)
    {
        var text = Clean(output);
        var opening = kind == JsonValueKind.Array ? '[' : '{';
        var start = 0;
        while (start < text.Length)
        {
            var end = text.IndexOf('\n', start);
            if (end < 0) end = text.Length;
            var first = start;
            while (first < end && char.IsWhiteSpace(text[first])) first++;
            if (first < end && text[first] == opening && TryParse(text[first..], out var document))
            {
                // The tool's lists are lists of objects; "[1] text" is a message that happens to start with an array.
                if (kind != JsonValueKind.Array || document.RootElement.EnumerateArray().All(item => item.ValueKind == JsonValueKind.Object)) return document;
                document.Dispose();
            }
            start = end + 1;
        }
        return null;
    }

    private static bool TryParse(string text, [NotNullWhen(true)] out JsonDocument? document)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(text), new JsonReaderOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        try
        {
            document = JsonDocument.ParseValue(ref reader);
            return true;
        }
        catch (JsonException)
        {
            document = null;
            return false;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool Contains(string output, string text) => output.Contains(text, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Lines(string output) => Clean(output).Split('\n').Select(line => line.TrimEnd('\r'));

    /// <summary>The text without terminal colour codes, which a tool run without <c>--no-color</c> writes around its messages.</summary>
    private static string Clean(string output) => output.Contains('\u001b') ? ColourCode().Replace(output, "") : output;

    [GeneratedRegex(@"\u001b\[[0-9;]*[A-Za-z]")]
    private static partial Regex ColourCode();

    [GeneratedRegex(@"^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.\-+]*)?$")]
    private static partial Regex VersionLine();

    [GeneratedRegex(@"^\d+")]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"[.!?](?=\s+[A-Z""'(])")]
    private static partial Regex SentenceEnd();
}
