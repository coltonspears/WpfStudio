using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Explorer;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// A row of an extension that writes down what is done to it.
/// </summary>
/// <param name="text">What it says.</param>
/// <param name="below">What is below it.</param>
internal sealed class SampleEntry(string text, params ExplorerEntry[] below) : ExplorerEntry
{
    public List<string> Calls { get; } = [];

    public EntryList Children { get; } = new() { Entries = below };

    public bool IsFile { get; init; }

    public Exception? Error { get; set; }

    public override string Text => Error is null ? text : throw Error;

    public override ContributedIcon? Icon => IsFile ? new ContributedIcon { FileName = text } : null;

    public override bool CanOpenOnClick => IsFile;

    public override bool CanTakeDrops => !IsFile;

    public override IEntryList? Below => IsFile ? null : Children;

    public override bool Open(EntryOpening opening)
    {
        Calls.Add($"open {opening}");

        return Error is null ? IsFile : throw Error;
    }

    public override bool ShowMenu(ScreenPoint point)
    {
        Calls.Add("menu");

        return true;
    }

    public override void Drag(EntryDragStep step, object arguments) => Calls.Add($"{step}");

    public override Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add("refresh");

        return Error is null ? Task.CompletedTask : throw Error;
    }
}
