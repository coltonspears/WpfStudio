using System.IO;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensibility.Ide.Problems;
using WpfStudio.Extensibility.Ide.Workspace;
using WpfStudio.Extensions.Host.Automation;

namespace WpfStudio.Extensions.Host.Generators;

/// <summary>
/// Runs the custom tool of a file when the file is saved, or when somebody asks for it.
/// </summary>
internal sealed class CustomTools : ObservableRecipient, ICustomTools, IRecipient<DocumentChangedMessage>
{
    private readonly IGeneratorTable _generators;
    private readonly IIdeCustomTools _settings;
    private readonly IIdeWorkspace _workspace;
    private readonly IIdeDocuments _documents;
    private readonly IIdeProblems _problems;
    private readonly Lazy<IAutomation> _automation;
    private readonly ITroubles _troubles;
    private readonly SemaphoreSlim _writing = new(1, 1);

    /// <summary>
    /// Begins to listen for files that are saved.
    /// </summary>
    /// <param name="generators">The tools.</param>
    /// <param name="settings">What projects say about their files.</param>
    /// <param name="workspace">The open solution.</param>
    /// <param name="documents">The open documents.</param>
    /// <param name="problems">Shows what a tool complains about.</param>
    /// <param name="automation">Has the objects that a tool can ask for.</param>
    /// <param name="troubles">Told when a tool fails.</param>
    /// <param name="messenger">Tells when a file is saved.</param>
    public CustomTools(
        IGeneratorTable generators,
        IIdeCustomTools settings,
        IIdeWorkspace workspace,
        IIdeDocuments documents,
        IIdeProblems problems,
        Lazy<IAutomation> automation,
        ITroubles troubles,
        IMessenger messenger)
        : base(messenger)
    {
        _generators = generators;
        _settings = settings;
        _workspace = workspace;
        _documents = documents;
        _problems = problems;
        _automation = automation;
        _troubles = troubles;
        IsActive = true;
    }

    /// <inheritdoc/>
    public void Receive(DocumentChangedMessage message)
    {
        if (message.Change == DocumentChange.Saved)
        {
            _ = RunAsync(message.Document.Path);
        }
    }

    /// <inheritdoc/>
    public async Task<bool> RunAsync(string file, CancellationToken cancellationToken = default)
    {
        if (_workspace.Solution?.ProjectOf(file) is not { } project || _generators.NamesFor(project.Path).Count == 0)
        {
            return false;
        }

        var setting = _settings.Find(project.Path, file);
        if (setting.Name is null || !_generators.NamesFor(project.Path).Contains(setting.Name, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var text = _documents.Find(file)?.Text ?? await File.ReadAllTextAsync(file, cancellationToken);
            if (Run(setting.Name, project.Path, new GeneratorInput(file, text, setting.Namespace)) is not { } made)
            {
                return false;
            }

            await KeepAsync(made, project.Path, file);

            return true;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _troubles.Tell(this, error);

            return false;
        }
    }

    // A file that is saved twice in a row has two tools at work, and both write the same file.
    private async Task KeepAsync(GeneratedFile made, string project, string file)
    {
        await _writing.WaitAsync();
        try
        {
            await File.WriteAllBytesAsync(made.Path, made.Content);
            if (_settings.Find(project, file).LastOutput != Path.GetFileName(made.Path))
            {
                await _settings.AddOutputAsync(project, file, made.Path);
            }
        }
        finally
        {
            _writing.Release();
        }
    }

    private static byte[] Take(IntPtr memory, uint length)
    {
        if (memory == IntPtr.Zero)
        {
            return [];
        }

        try
        {
            var content = new byte[length];
            Marshal.Copy(memory, content, 0, content.Length);

            return content;
        }
        finally
        {
            Marshal.FreeCoTaskMem(memory);
        }
    }

    // What the tool complains about is shown also when it fails, because that usually says why.
    private GeneratedFile? Run(string name, string project, GeneratorInput input)
    {
        var messages = new GeneratorMessages(name, input.File);
        var tool = _generators.Create(name, project);
        try
        {
            return tool is null ? null : Generate(tool, input, messages);
        }
        catch (Exception error)
        {
            messages.Add($"The custom tool {name} failed: {error.Message}");

            throw;
        }
        finally
        {
            (tool as IDisposable)?.Dispose();
            _problems.Set($"custom tool:{input.File}", messages.Problems);
        }
    }

    private GeneratedFile? Generate(IVsSingleFileGenerator tool, GeneratorInput input, GeneratorMessages messages)
    {
        (tool as IObjectWithSite)?.SetSite(new GeneratorSite(_automation.Value.ItemAt(input.File)));
        var memory = new IntPtr[1];
        var result = tool.Generate(input.File, input.Text, input.Namespace, memory, out var length, messages);
        var content = Take(memory[0], length);
        if (ErrorHandler.Failed(result))
        {
            if (messages.Problems.Count == 0)
            {
                messages.Add("The custom tool made nothing and didn't say why.");
            }

            return null;
        }

        ErrorHandler.ThrowOnFailure(tool.DefaultExtension(out var extension));

        return new GeneratedFile(Path.ChangeExtension(input.File, extension), content);
    }

    private sealed record GeneratorInput(string File, string Text, string Namespace);

    private sealed record GeneratedFile(string Path, byte[] Content);
}
