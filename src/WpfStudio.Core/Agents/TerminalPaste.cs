using System.Text;

namespace WpfStudio.Core.Agents;

/// <summary>
/// Prepares text for a terminal program's prompt so that it arrives as text and nothing else: it is never submitted,
/// and it cannot carry a control sequence. A compiler message or a test name comes from files the user did not
/// write, so it is treated as untrusted here.
/// </summary>
public static class TerminalPaste
{
    private const string Start = "\u001b[200~";
    private const string End = "\u001b[201~";

    /// <summary>What the user pastes, with its lines but without anything that could end the paste early or act as a key.</summary>
    public static string Clean(string text) => string.Concat(text.Where(c => c is '\r' or '\n' or '\t' || !char.IsControl(c)));

    /// <param name="bracketed">
    /// The program asked for bracketed paste, so line breaks stay line breaks inside the paste. Without it a line
    /// break would be read as the Enter key, so the text is put on one line.
    /// </param>
    public static string Encode(string text, bool bracketed)
    {
        var clean = new StringBuilder(text.Length);
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            if (c == '\n') clean.Append(bracketed ? '\r' : ' ');
            else if (c == '\t') clean.Append(bracketed ? '\t' : ' ');
            // Escape and the other control characters could end the paste early or drive the program's keyboard handling.
            else if (!char.IsControl(c)) clean.Append(c);
        }
        var body = bracketed ? clean.ToString() : string.Join(' ', clean.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (body.Length == 0) return "";
        return bracketed ? Start + body + End : body;
    }
}

/// <summary>
/// Follows a terminal program's output to know whether it asked for bracketed paste (<c>ESC [ ? 2004 h</c>) and has
/// not turned it off again. Output arrives in arbitrary pieces, so a sequence may be split across calls.
/// </summary>
public sealed class BracketedPasteTracker
{
    private const int MaximumParameters = 32;
    private readonly StringBuilder _parameters = new();
    private int _state;
    private volatile bool _enabled;

    /// <summary>Safe to read from any thread; <see cref="Observe"/> is called by the one thread that reads the output.</summary>
    public bool Enabled => _enabled;

    /// <summary>Raised on the reading thread the first time the program asks for bracketed paste, which is also a sign that it is ready for input.</summary>
    public event Action? FirstEnabled;
    private bool _announced;

    public void Observe(ReadOnlySpan<byte> output)
    {
        foreach (var value in output)
        {
            switch (_state)
            {
                case 1 when value == (byte)'[': _state = 2; continue;
                case 2 when value == (byte)'?': _state = 3; _parameters.Clear(); continue;
                case 3 when value is (byte)';' or (>= (byte)'0' and <= (byte)'9') && _parameters.Length < MaximumParameters:
                    _parameters.Append((char)value);
                    continue;
                case 3 when value is (byte)'h' or (byte)'l':
                    if (_parameters.ToString().Split(';').Contains("2004")) Set(value == (byte)'h');
                    break;
            }
            _state = value == 0x1b ? 1 : 0;
        }
    }

    private void Set(bool enabled)
    {
        _enabled = enabled;
        if (!enabled || _announced) return;
        _announced = true;
        FirstEnabled?.Invoke();
    }
}
