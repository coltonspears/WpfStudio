using System.IO;
using WpfStudio.Core.Git;

namespace WpfStudio.App.Features.Git;

public sealed partial class GitService
{
    /// <summary>Adds a rule to the <c>.gitignore</c> at the repository's root, which is made when there is none.</summary>
    public async Task<string> IgnoreAsync(string root, string rule, CancellationToken cancellationToken = default)
    {
        var file = Path.Combine(root, ".gitignore");
        var text = File.Exists(file) ? await File.ReadAllTextAsync(file, cancellationToken) : "";
        var changed = GitIgnoreRules.Add(text, rule);
        if (changed == text) return $".gitignore already has {rule}";
        await File.WriteAllTextAsync(file, changed, cancellationToken);
        return $"Added {rule} to .gitignore";
    }
}
