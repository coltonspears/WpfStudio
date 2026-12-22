using System.Text;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// How the worker reads a model source or XAML file from disk. A file that fits its budget is read whole and decoded once; the text,
/// the state and the encoding chosen must be what the earlier reading through a <see cref="StreamReader"/> gave, kept here as
/// <see cref="ReferenceAsync(string, int, bool)"/>.
/// </summary>
public sealed class PerfPassDiskTextTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "WpfStudio-disktext-" + Guid.NewGuid().ToString("N"));

    public PerfPassDiskTextTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    public static TheoryData<string, byte[]> Files()
    {
        var data = new TheoryData<string, byte[]>
        {
            { "empty", [] },
            { "ascii", "class A { }\r\n"u8.ToArray() },
            { "utf-8 without a mark", Encoding.UTF8.GetBytes("// © café ✓ 𝄞\nclass A { }") },
            { "utf-8 with a mark", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("<Grid Tag=\"é\"/>")] },
            { "utf-8 with a mark and an invalid byte", [0xEF, 0xBB, 0xBF, 0x41, 0xFF, 0x42] },
            { "utf-8 with a mark and a cut sequence at the end", [0xEF, 0xBB, 0xBF, 0x41, 0xE2, 0x82] },
            { "utf-16 little endian", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("class Ü { }")] },
            { "utf-16 little endian, odd length", [0xFF, 0xFE, 0x41, 0x00, 0x42] },
            { "utf-16 big endian", [0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("class Ü { }")] },
            { "utf-32 little endian", [0xFF, 0xFE, 0x00, 0x00, .. Encoding.UTF32.GetBytes("class 𝄞 { }")] },
            { "utf-32 big endian", [0x00, 0x00, 0xFE, 0xFF, .. new UTF32Encoding(true, false).GetBytes("class A { }")] },
            { "only a utf-16 mark", [0xFF, 0xFE] },
            { "the start of a utf-8 mark", [0xEF, 0xBB] },
            { "latin-1 copyright sign, no mark", [0x2F, 0x2F, 0x20, 0xA9, 0x0A, 0x41] },
            { "a cut utf-8 sequence at the end, no mark", [0x41, 0xE2, 0x82] },
            { "a NUL byte", [0x41, 0x00, 0x42] },
            { "exactly the budget", Encoding.UTF8.GetBytes(new string('x', Budget)) },
            { "one character over the budget", Encoding.UTF8.GetBytes(new string('x', Budget + 1)) },
            { "over the budget in bytes, within it in characters", Encoding.UTF8.GetBytes(new string('é', Budget / 2 + 10)) },
            { "over the budget in bytes and characters", Encoding.UTF8.GetBytes(new string('é', Budget + 10)) },
            { "over four times the budget", new byte[Budget * 4 + 8] },
        };
        // Random bytes, half of them behind a mark, many of them not valid UTF-8.
        var random = new Random(20261217);
        byte[][] marks = [[], [0xEF, 0xBB, 0xBF], [0xFF, 0xFE], [0xFE, 0xFF], [0xFF, 0xFE, 0, 0], [0, 0, 0xFE, 0xFF]];
        for (int i = 0; i < 40; i++)
        {
            var body = new byte[random.Next(0, 64)];
            random.NextBytes(body);
            if (i % 3 == 0) for (int b = 0; b < body.Length; b++) body[b] &= 0x7F;
            data.Add($"random {i}", [.. marks[i % marks.Length], .. body]);
        }
        return data;
    }

    private const int Budget = 64;

    [Theory]
    [MemberData(nameof(Files))]
    public async Task ReadsWhatTheStreamReaderRead(string name, byte[] bytes)
    {
        var path = Path.Combine(_folder, name.Replace(' ', '-') + ".txt");
        await File.WriteAllBytesAsync(path, bytes);
        foreach (bool codePageSource in new[] { false, true })
        {
            var expected = await ReferenceAsync(path, Budget, codePageSource);
            var actual = await WorkspaceEngine.ReadBoundedTextAsync(path, Budget, CancellationToken.None, codePageSource);
            Assert.Equal(expected, (actual.Text, actual.State, actual.Status));
        }
    }

    [Fact]
    public async Task AMissingFileIsReportedAsMissing()
    {
        var read = await WorkspaceEngine.ReadBoundedTextAsync(Path.Combine(_folder, "none.cs"), Budget, CancellationToken.None, codePageSource: true);
        Assert.Equal((null, "Missing"), (read.Text, read.State));
    }

    /// <summary>The reading this replaced, unchanged but for the legacy encoding, which it took from the engine.</summary>
    private static async Task<(string? Text, string State, string? Status)> ReferenceAsync(string path, int maximumCharacters, bool codePageSource)
    {
        try
        {
            return await ReferenceAsync(path, maximumCharacters, new UTF8Encoding(false, true));
        }
        catch (DecoderFallbackException) when (codePageSource)
        {
            try
            {
                return await ReferenceAsync(path, maximumCharacters, LegacyEncoding());
            }
            catch (DecoderFallbackException exception)
            {
                return (null, "Unavailable", $"The source file could not be read ({exception.GetType().Name}).");
            }
        }
        catch (DecoderFallbackException exception)
        {
            return (null, "Unavailable", $"The source file could not be read ({exception.GetType().Name}).");
        }
    }

    private static async Task<(string? Text, string State, string? Status)> ReferenceAsync(string path, int maximumCharacters, Encoding unmarked)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length > (long)maximumCharacters * 4 + 4) return (null, "TooLarge", "The source file exceeds the text read budget.");
        using var reader = new StreamReader(stream, unmarked, detectEncodingFromByteOrderMarks: true, bufferSize: 8192, leaveOpen: true);
        var text = new StringBuilder(Math.Min(maximumCharacters, 8192));
        var buffer = new char[8192];
        while (true)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, maximumCharacters - text.Length + 1)));
            if (read == 0) return (text.ToString(), "Read", null);
            if (text.Length + read > maximumCharacters) return (null, "TooLarge", "The source file exceeds the text read budget.");
            text.Append(buffer, 0, read);
        }
    }

    /// <summary>The engine's choice: the system's ANSI code page, or Latin-1 where there is none.</summary>
    private static Encoding LegacyEncoding()
    {
        try
        {
            if (CodePagesEncodingProvider.Instance.GetEncoding(0) is { CodePage: not (65001 or 1200 or 1201 or 12000 or 12001) } ansi) return ansi;
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException) { }
        return Encoding.Latin1;
    }
}
