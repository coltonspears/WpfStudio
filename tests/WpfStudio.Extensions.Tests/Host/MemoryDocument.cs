using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Tests.Host;

/// <summary>
/// An open document that is nothing but its text.
/// </summary>
/// <param name="path">The file.</param>
/// <param name="text">The text.</param>
internal sealed class MemoryDocument(string path, string text) : IIdeDocument
{
    public string Path => path;

    public string Language => "C#";

    public bool IsDirty { get; set; }

    public bool IsReadOnly => false;

    public string Text { get; private set; } = text;

    public int Caret { get; private set; }

    public int SelectionStart { get; private set; }

    public int SelectionLength { get; private set; }

    public int TabSize => 4;

    public IReadOnlyDictionary<string, string> Conventions { get; } = new Dictionary<string, string>();

    public void Edit(IReadOnlyList<DocumentEdit> edits)
    {
        foreach (var edit in edits.OrderByDescending(edit => edit.Start))
        {
            Text = Text[..edit.Start] + edit.Text + Text[(edit.Start + edit.Length)..];
        }

        IsDirty = true;
    }

    public void Select(int start, int length)
    {
        SelectionStart = start;
        SelectionLength = length;
        Caret = start + length;
    }
}
