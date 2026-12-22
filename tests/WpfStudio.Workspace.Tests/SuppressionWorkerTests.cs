using System.Diagnostics;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Suppressing a problem through the worker, against a real restored class library loaded through MSBuild.</summary>
public sealed class SuppressionWorkerTests : IAsyncLifetime
{
    private const string Text = "namespace Shop;\npublic class Orders\n{\n    public void Count(int unusedParameter)\n    {\n        int unused;\n    }\n}\n";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-Suppression-" + Guid.NewGuid().ToString("N"));
    private string Project => Path.Combine(_directory, "Library.csproj");
    private string Source => Path.Combine(_directory, "Orders.cs");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Source, Text);
        using var restore = Process.Start(new ProcessStartInfo("dotnet", "restore --nologo -v q") { WorkingDirectory = _directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await restore.WaitForExitAsync();
        Assert.Equal(0, restore.ExitCode);
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task AProblemIsSuppressedInSourceOrInTheSuppressionFile()
    {
        await using var engine = new WorkspaceClient();
        await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        var update = await engine.UpdateDocumentAsync(new(Source, Text, 1));
        var warning = Assert.Single(update.Diagnostics, diagnostic => diagnostic.Id == "CS0168");
        // The help link comes with the problem, for "Open documentation".
        Assert.False(string.IsNullOrEmpty(warning.HelpLink));

        var inSource = await engine.SuppressDiagnosticAsync(new(Source, 1, warning.Id, warning.Start, warning.Length, warning.Line, warning.Column, SuppressionTarget.Source));
        var edit = Assert.Single(inSource.Documents);
        Assert.Equal(1, edit.Version);
        Assert.Contains("        #pragma warning disable CS0168\n        int unused;\n        #pragma warning restore CS0168\n", Apply(Text, edit.Edits));

        // A build problem has only a line and a column.
        var byLine = await engine.SuppressDiagnosticAsync(new(Source, 1, warning.Id, 0, 0, warning.Line, warning.Column, SuppressionTarget.Source));
        Assert.Equal(Apply(Text, edit.Edits), Apply(Text, Assert.Single(byLine.Documents).Edits));

        var compiler = await Assert.ThrowsAnyAsync<Exception>(() => engine.SuppressDiagnosticAsync(new(Source, 1, warning.Id, warning.Start, warning.Length, warning.Line, warning.Column, SuppressionTarget.SuppressionFile)));
        Assert.Contains("in source", compiler.Message);

        var parameter = Text.IndexOf("unusedParameter", StringComparison.Ordinal);
        var inFile = await engine.SuppressDiagnosticAsync(new(Source, 1, "IDE0060", parameter, "unusedParameter".Length, 4, 26, SuppressionTarget.SuppressionFile));
        var created = Assert.Single(inFile.Documents);
        Assert.True(created.Create);
        // Beside the project file. (The temporary folder can be named in its short form on Windows, so the folder is not compared as text.)
        Assert.Equal("GlobalSuppressions.cs", Path.GetFileName(created.Path));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(created.Path)!, "Library.csproj")));
        var file = Apply("", created.Edits);
        Assert.Contains("[assembly: SuppressMessage(\"Style\", \"IDE0060:", file);
        Assert.Contains("Scope = \"member\", Target = \"~M:Shop.Orders.Count(System.Int32)\")]", file);
    }

    [Fact]
    public async Task ACompilerErrorCannotBeSuppressed()
    {
        await using var engine = new WorkspaceClient();
        await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        const string broken = "namespace Shop;\npublic class Orders\n{\n    int Count() => \"none\";\n}\n";
        var update = await engine.UpdateDocumentAsync(new(Source, broken, 1));
        var error = Assert.Single(update.Diagnostics, diagnostic => diagnostic.Severity == "Error");
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => engine.SuppressDiagnosticAsync(new(Source, 1, error.Id, error.Start, error.Length, error.Line, error.Column, SuppressionTarget.Source)));
        Assert.Contains("cannot be suppressed", refused.Message);
    }

    private static string Apply(string text, IReadOnlyList<TextEdit> edits) =>
        edits.OrderByDescending(edit => edit.Start).Aggregate(text, (current, edit) => current.Remove(edit.Start, edit.Length).Insert(edit.Start, edit.NewText));
}
