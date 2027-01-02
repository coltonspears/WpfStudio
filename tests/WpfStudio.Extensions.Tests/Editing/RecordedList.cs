using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.Extensions.Tests.Editing;

/// <summary>
/// Stands for a list on the screen, and remembers what was done to it.
/// </summary>
internal sealed class RecordedList(ICompletionItem selected) : IShownCompletion
{
    public int Closings { get; private set; }

    public ICompletionItem? Selected => selected;

    public void Accept()
    {
        // Nobody takes it here.
    }

    public void Close() => Closings++;
}
