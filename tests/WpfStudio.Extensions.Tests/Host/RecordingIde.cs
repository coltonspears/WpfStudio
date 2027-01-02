using WpfStudio.Contracts;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// Stands in for the window and writes down what extensions do with it.
/// </summary>
internal sealed class RecordingIde : IIdeOutput, IIdeStatus, IIdeDialogs, IIdeInfoBars, IIdePanes, IIdeTheme, IIdeCommands, IIdeBrowser, IIdeMenus, IFileDialogService
{
    public List<string> Calls { get; } = [];

    public Dictionary<string, string> Outputs { get; } = [];

    public int Answer { get; set; }

    public IdeQuestion? Question { get; private set; }

    public InfoBarContribution? InfoBar { get; private set; }

    public Action WhileMenuIsOpen { get; set; } = () => { };

    public string Text { get; set; } = "Ready";

    public object? OwnerWindow => null;

    public void Write(string name, string text) => Outputs[name] = Outputs.GetValueOrDefault(name) + text;

    public void Clear(string name) => Outputs.Remove(name);

    void IIdeOutput.Show(string name) => Calls.Add($"output {name}");

    public IIdeProgress Begin(string text) => new Progress(this, text);

    public int Ask(IdeQuestion question)
    {
        Question = question;

        return Answer;
    }

    public string? AskText(IdeQuestion question, string text)
    {
        Question = question;

        return Answer == 0 ? text + "!" : null;
    }

    public IDisposable Show(InfoBarContribution infoBar)
    {
        InfoBar = infoBar;

        return new Progress(this, infoBar.Text);
    }

    void IIdePanes.Show(string id) => Calls.Add($"pane {id}");

    public void Close(string id) => Calls.Add($"close {id}");

    public void SetTitle(string id, string title) => Calls.Add($"title {title}");

    public void SetToolbar(string id, string place) => Calls.Add($"toolbar {place}");

    public bool IsShown(string id) => Calls.LastOrDefault(call => call.EndsWith(id, StringComparison.Ordinal))?.StartsWith("pane", StringComparison.Ordinal) == true;

    public uint ColorOf(string name) => name == "Text" ? 0xFF112233 : 0xFF445566;

    public object? DrawIcon(string name) => null;

    public bool CanRun(string name) => name == "File.SaveAll";

    public Task? RunAsync(string name, string? argument)
    {
        Calls.Add($"run {name} {argument}".TrimEnd());

        return CanRun(name) ? Task.CompletedTask : null;
    }

    public bool Show(string place, ScreenPoint point)
    {
        Calls.Add($"menu {place} {point.X},{point.Y}");
        WhileMenuIsOpen();

        return true;
    }

    public bool Open(string address)
    {
        Calls.Add($"browse {address}");

        return true;
    }

    public Task<string?> OpenFileAsync(string title, string filter, string? initialDirectory = null) => ChooseAsync($"open {title} {filter}");

    public Task<string?> SaveFileAsync(string title, string filter, string? suggestedFileName = null) => ChooseAsync($"save {title} {filter} {suggestedFileName}");

    public Task<string?> OpenFolderAsync(string title, string? initialDirectory = null) => ChooseAsync($"folder {title}");

    private Task<string?> ChooseAsync(string call)
    {
        Calls.Add(call);

        return Task.FromResult<string?>(null);
    }

    private sealed class Progress(RecordingIde ide, string text) : IIdeProgress
    {
        public void Report(string text, double? fraction) => ide.Calls.Add($"progress {text} {fraction}".TrimEnd());

        public void Dispose() => ide.Calls.Add($"end {text}");
    }
}
