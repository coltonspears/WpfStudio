using WpfStudio.Extensibility.Ide.Workspace;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// The custom tools of files, without a project file.
/// </summary>
internal sealed class MemoryCustomTools : IIdeCustomTools
{
    private readonly Dictionary<string, CustomTool> _tools = [];

    /// <summary>
    /// How often a made file was added to a project.
    /// </summary>
    public int Additions { get; private set; }

    /// <inheritdoc/>
    public CustomTool Find(string project, string file) => _tools.GetValueOrDefault(file) ?? new CustomTool(null, "Own", null);

    /// <inheritdoc/>
    public Task SetAsync(string project, string file, string? tool)
    {
        _tools[file] = Find(project, file) with { Name = tool };

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task AddOutputAsync(string project, string file, string output)
    {
        Additions++;
        _tools[file] = Find(project, file) with { LastOutput = Path.GetFileName(output) };

        return Task.CompletedTask;
    }
}
