using System.Globalization;
using System.Text;

namespace WpfStudio.Extensions.Registration;

/// <summary>
/// Reads registration files (<c>.pkgdef</c>), which look like exported registry keys with variables such as
/// <c>$PackageFolder$</c>.
/// </summary>
public static class PkgdefReader
{
    /// <summary>
    /// The variable for the folder the registration file is in.
    /// </summary>
    public const string PackageFolder = "$PackageFolder$";

    private const string RootKey = "$RootKey$";

    /// <summary>
    /// Reads a file's sections. Lines that can't be read are left out: Visual Studio does the same.
    /// </summary>
    public static IReadOnlyList<PkgdefSection> Read(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        return Read(reader.ReadToEnd());
    }

    /// <summary>
    /// Reads the sections of a file's text.
    /// </summary>
    public static IReadOnlyList<PkgdefSection> Read(string text)
    {
        var sections = new List<PkgdefSection>();
        List<PkgdefValue>? values = null;
        foreach (var line in JoinedLines(text))
        {
            if (line.StartsWith('['))
            {
                values = [];
                sections.Add(new PkgdefSection(KeyOf(line), values));
            }
            else if (values is not null && ReadValue(line) is { } value)
            {
                values.Add(value);
            }
        }

        return sections;
    }

    // Binary values go over several lines, each but the last ending in a backslash.
    private static IEnumerable<string> JoinedLines(string text)
    {
        var pending = new StringBuilder();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (pending.Length == 0 && (line.Length == 0 || line.StartsWith(';') || line.StartsWith("//", StringComparison.Ordinal)))
            {
                continue;
            }

            if (line.EndsWith('\\') && !line.StartsWith('['))
            {
                pending.Append(line.TrimEnd('\\'));
                continue;
            }

            yield return pending.Append(line).ToString();
            pending.Clear();
        }

        if (pending.Length > 0)
        {
            yield return pending.ToString();
        }
    }

    private static string KeyOf(string line)
    {
        var end = line.LastIndexOf(']');
        var key = end > 0 ? line[1..end] : line[1..];

        return key.StartsWith(RootKey, StringComparison.OrdinalIgnoreCase) ? key[RootKey.Length..].Trim('\\') : key.Trim('\\');
    }

    private static PkgdefValue? ReadValue(string line)
    {
        string name;
        int next;
        if (line.StartsWith('@'))
        {
            name = "";
            next = 1;
        }
        else if (line.StartsWith('"') && ReadQuoted(line, 0) is { } quoted)
        {
            name = quoted.Text;
            next = quoted.End;
        }
        else
        {
            return null;
        }

        var equals = line.IndexOf('=', next);

        return equals < 0 ? null : ReadData(name, line[(equals + 1)..].Trim());
    }

    private static PkgdefValue? ReadData(string name, string data)
    {
        if (data.StartsWith('"'))
        {
            return ReadQuoted(data, 0) is { } quoted ? new PkgdefValue(name, quoted.Text, null, null) : null;
        }

        var colon = data.IndexOf(':');
        if (colon < 0)
        {
            return null;
        }

        var kind = data[..colon].Trim().ToLowerInvariant();
        var content = data[(colon + 1)..].Trim();

        return kind switch
        {
            "dword" or "qword" => ReadNumber(content) is { } number ? new PkgdefValue(name, null, number, null) : null,
            "hex(2)"           => new PkgdefValue(name, Encoding.Unicode.GetString(ReadBytes(content)).TrimEnd('\0'), null, null),
            "hex(7)"           => new PkgdefValue(name, Encoding.Unicode.GetString(ReadBytes(content)).TrimEnd('\0').Replace('\0', ';'), null, null),
            _                  => kind.StartsWith("hex", StringComparison.Ordinal) ? new PkgdefValue(name, null, null, ReadBytes(content)) : null
        };
    }

    private static long? ReadNumber(string content)
    {
        var digits = content.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? content[2..] : content;

        return long.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    private static byte[] ReadBytes(string content) =>
    [
        .. content
            .Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => byte.TryParse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value) ? value : (byte)0)
    ];

    // Tools write paths with single and with double backslashes, so both mean one.
    private static QuotedText? ReadQuoted(string line, int start)
    {
        var text = new StringBuilder();
        for (var index = start + 1; index < line.Length; index++)
        {
            var current = line[index];
            if (current == '"')
            {
                return new QuotedText(text.ToString(), index + 1);
            }

            if (current == '\\' && index + 1 < line.Length && line[index + 1] is '\\' or '"' && !IsLastQuote(line, index + 1))
            {
                index++;
                current = line[index];
            }

            text.Append(current);
        }

        return null;
    }

    // "$PackageFolder$\" ends in a backslash that escapes nothing.
    private static bool IsLastQuote(string line, int index) => line[index] == '"' && line.AsSpan(index + 1).Trim().IsEmpty;

    private sealed record QuotedText(string Text, int End);
}
