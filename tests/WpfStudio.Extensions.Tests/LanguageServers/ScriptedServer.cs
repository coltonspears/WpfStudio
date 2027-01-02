using System.Text;
using Nerdbank.Streams;
using Newtonsoft.Json.Linq;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Tests.LanguageServers;

/// <summary>
/// A language server with fixed answers. It reads and writes the protocol by itself, so that it checks what WpfStudio really sends.
/// </summary>
internal sealed class ScriptedServer
{
    private readonly Lock _gate = new();
    private readonly List<HeardMessage> _heard = [];
    private readonly Dictionary<int, TaskCompletionSource<JToken?>> _questions = [];
    private Stream? _stream;
    private int _asked;

    /// <summary>
    /// What it says that it can do.
    /// </summary>
    public string Abilities { get; set; } = """{ "textDocumentSync": { "openClose": true, "change": 2, "save": { "includeText": true } } }""";

    /// <summary>
    /// The answer to each question.
    /// </summary>
    public Dictionary<string, Func<JToken, string>> Answers { get; } = [];

    /// <summary>
    /// How often it was started.
    /// </summary>
    public int Starts { get; private set; }

    /// <summary>
    /// The names of the messages that came.
    /// </summary>
    public IReadOnlyList<string> Methods => [.. All().Select(message => message.Method)];

    /// <summary>
    /// Starts it.
    /// </summary>
    public ServerStreams Start()
    {
        var (own, others) = FullDuplexStream.CreatePair();
        _stream = own;
        Starts++;
        _ = Task.Run(() => ListenAsync(own));

        return new ServerStreams(others, others);
    }

    /// <summary>
    /// Ends it without a word.
    /// </summary>
    public void Crash() => _stream?.Dispose();

    /// <summary>
    /// Tells WpfStudio something.
    /// </summary>
    /// <param name="method">The message's name.</param>
    /// <param name="parameters">What it says.</param>
    public void Tell(string method, string parameters) => Write(new JObject
    {
        ["jsonrpc"] = "2.0",
        ["method"] = method,
        ["params"] = JToken.Parse(parameters)
    });

    /// <summary>
    /// Asks WpfStudio something.
    /// </summary>
    /// <param name="method">The message's name.</param>
    /// <param name="parameters">What it says.</param>
    /// <returns>The answer.</returns>
    public Task<JToken?> AskAsync(string method, string parameters)
    {
        var answer = new TaskCompletionSource<JToken?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _questions.Add(++_asked, answer);
        }

        Write(new JObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = _asked,
            ["method"] = method,
            ["params"] = JToken.Parse(parameters)
        });

        return answer.Task;
    }

    /// <summary>
    /// Waits for a message.
    /// </summary>
    /// <param name="method">Its name.</param>
    /// <param name="number">Which one of that name, from 1.</param>
    /// <returns>What it says.</returns>
    public async Task<JToken> HearAsync(string method, int number = 1)
    {
        for (var turn = 0; turn < 500; turn++)
        {
            if (All().Where(message => message.Method == method).ElementAtOrDefault(number - 1) is { } message)
            {
                return message.Parameters;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException($"{method} didn't come. Heard: {string.Join(", ", Methods)}");
    }

    private List<HeardMessage> All()
    {
        lock (_gate)
        {
            return [.. _heard];
        }
    }

    private async Task ListenAsync(Stream stream)
    {
        try
        {
            while (await ReadAsync(stream) is { } message)
            {
                Take(message);
            }
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // The connection has ended.
        }
    }

    private void Take(JObject message)
    {
        if (message["method"]?.Value<string>() is not { } method)
        {
            TakeAnswer(message);

            return;
        }

        var parameters = message["params"] ?? JValue.CreateNull();
        lock (_gate)
        {
            _heard.Add(new HeardMessage(method, parameters));
        }

        if (message["id"] is not { } id)
        {
            return;
        }

        var answer = method == "initialize" ? $$"""{ "capabilities": {{Abilities}} }""" : Answers.GetValueOrDefault(method)?.Invoke(parameters) ?? "null";
        Write(new JObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["result"] = JToken.Parse(answer)
        });
    }

    private void TakeAnswer(JObject message)
    {
        lock (_gate)
        {
            if (_questions.Remove(message["id"]?.Value<int>() ?? 0, out var question))
            {
                question.SetResult(message["result"]);
            }
        }
    }

    private void Write(JObject message)
    {
        var body = Encoding.UTF8.GetBytes(message.ToString());
        lock (_gate)
        {
            _stream?.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            _stream?.Write(body);
            _stream?.Flush();
        }
    }

    private static async Task<JObject?> ReadAsync(Stream stream)
    {
        var header = new StringBuilder();
        var one = new byte[1];
        while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await stream.ReadAsync(one) == 0)
            {
                return null;
            }

            header.Append((char)one[0]);
        }

        var length = header
            .ToString()
            .Split("\r\n")
            .First(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))[15..];
        var body = new byte[int.Parse(length, System.Globalization.CultureInfo.InvariantCulture)];
        await stream.ReadExactlyAsync(body);

        return JObject.Parse(Encoding.UTF8.GetString(body));
    }

    private sealed record HeardMessage(string Method, JToken Parameters);
}
