using WpfStudio.Extensibility.Ide.Documents;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// The lines of a document, for extensions that count in lines and places in them.
/// </summary>
/// <param name="document">The document.</param>
internal sealed class DocumentLines(IIdeDocument document)
{
    private readonly List<int> _starts = [0];
    private string _read = "";

    /// <summary>
    /// The whole text.
    /// </summary>
    public string Text
    {
        get
        {
            var text = document.Text;
            if (!ReferenceEquals(text, _read))
            {
                _read = text;
                _starts.Clear();
                _starts.Add(0);
                for (var index = 0; index < text.Length; index++)
                {
                    if (text[index] == '\n' || (text[index] == '\r' && (index + 1 == text.Length || text[index + 1] != '\n')))
                    {
                        _starts.Add(index + 1);
                    }
                }
            }

            return _read;
        }
    }

    /// <summary>
    /// How many lines there are.
    /// </summary>
    public int Count => Text.Length == 0 ? 1 : _starts.Count;

    /// <summary>
    /// How long a line is without its end.
    /// </summary>
    /// <param name="line">Its number, from 0. There must be such a line.</param>
    public int LengthOf(int line)
    {
        var text = Text;
        var start = _starts[line];
        var end = line + 1 < _starts.Count ? _starts[line + 1] : text.Length;
        while (end > start && text[end - 1] is '\r' or '\n')
        {
            end--;
        }

        return end - start;
    }

    /// <summary>
    /// The position of a place, or null when there is no such line.
    /// </summary>
    /// <param name="line">The number of the line, from 0.</param>
    /// <param name="index">The place in the line. One behind its end stands for the end.</param>
    public int? PositionOf(int line, int index) => line >= 0 && line < Count && index >= 0 ? _starts[line] + Math.Min(index, LengthOf(line)) : null;

    /// <summary>
    /// The line that a position is in.
    /// </summary>
    /// <param name="position">The position.</param>
    public int LineOf(int position)
    {
        _ = Text;
        var found = _starts.BinarySearch(position);

        return found >= 0 ? found : ~found - 1;
    }

    /// <summary>
    /// Where a line begins.
    /// </summary>
    /// <param name="line">Its number, from 0. There must be such a line.</param>
    public int StartOf(int line)
    {
        _ = Text;

        return _starts[line];
    }
}
