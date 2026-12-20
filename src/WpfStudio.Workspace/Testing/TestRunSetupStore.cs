using System.Text.Json.Serialization;
using WpfStudio.Core;

namespace WpfStudio.Workspace.Testing;

/// <summary>A run setup as it is written to disk, with each variable's value protected.</summary>
public sealed class TestRunSetupFile
{
    /// <summary>Fields this build does not know, such as a newer build's, kept so that saving does not drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }

    public string? SettingsFile { get; set; }
    public List<TestRunSetupFileVariable> Environment { get; set; } = [];
    public string? Configuration { get; set; }
    public string? Framework { get; set; }
    public string? ExtraArguments { get; set; }
}

public sealed class TestRunSetupFileVariable
{
    public string Name { get; set; } = "";
    /// <summary>The value as <see cref="TestRunSetupStore"/>'s protection wrote it, never as it was typed.</summary>
    public string ProtectedValue { get; set; } = "";
}

/// <summary>
/// Keeps each workspace's run setup in the WpfStudio profile, never in the repository: one file per workspace, named by a hash of its path.
/// Variable values pass through <paramref name="protect"/> on their way to disk and back through <paramref name="unprotect"/>, which the
/// application makes Windows data protection for the signed-in user. A value that cannot be read back, as on another account, is left empty.
/// </summary>
public sealed class TestRunSetupStore(string directory, Func<string, string> protect, Func<string, string> unprotect)
{
    private readonly WorkspaceStateStore<TestRunSetupFile> _files = new("test-run-setup", directory);

    /// <summary>The setup, and the names of the variables whose values could not be read back.</summary>
    public async Task<(TestRunSetup Setup, IReadOnlyList<string> Unreadable)> LoadAsync(string workspacePath, CancellationToken cancellationToken = default)
    {
        if ((await _files.LoadAsync(workspacePath, cancellationToken).ConfigureAwait(false)).FirstOrDefault() is not { } file) return (TestRunSetup.None, []);
        var unreadable = new List<string>();
        var variables = new List<TestRunSetupVariable>();
        foreach (var variable in file.Environment ?? [])
        {
            if (string.IsNullOrEmpty(variable.Name)) continue;
            string value;
            try
            {
                value = variable.ProtectedValue.Length == 0 ? "" : unprotect(variable.ProtectedValue);
            }
            catch (Exception exception) when (exception is System.Security.Cryptography.CryptographicException or FormatException)
            {
                value = "";
                unreadable.Add(variable.Name);
            }
            variables.Add(new(variable.Name, value));
        }
        return (new(Blank(file.SettingsFile), variables, Blank(file.Configuration), Blank(file.Framework), Blank(file.ExtraArguments)), unreadable);
    }

    public Task SaveAsync(string workspacePath, TestRunSetup setup, CancellationToken cancellationToken = default) => _files.SaveAsync(workspacePath,
    [
        new TestRunSetupFile
        {
            SettingsFile = Blank(setup.SettingsFile), Configuration = Blank(setup.Configuration), Framework = Blank(setup.Framework), ExtraArguments = Blank(setup.ExtraArguments),
            Environment = [.. setup.Variables.Select(variable => new TestRunSetupFileVariable { Name = variable.Name, ProtectedValue = variable.Value.Length == 0 ? "" : protect(variable.Value) })],
        }
    ], cancellationToken);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
