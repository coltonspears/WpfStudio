using System.Net;
using System.Net.Sockets;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.Mcp.Tests;

/// <summary>Changes the process's environment and current directory, so nothing else may run beside it.</summary>
[CollectionDefinition(nameof(ProcessWideState), DisableParallelization = true)]
public sealed class ProcessWideState;

[Collection(nameof(ProcessWideState))]
public sealed class McpHostIsolationTests
{
    /// <summary>
    /// ASP.NET Core reads listen addresses from the environment and from an appsettings.json in the current directory.
    /// WpfStudio's current directory is wherever it was started, which can be a web project with exactly such a file.
    /// </summary>
    [Fact]
    public async Task NeitherTheEnvironmentNorTheCurrentDirectoryAddsAnAddress()
    {
        int fromEnvironment = McpTestServer.FreePort(), fromFile = McpTestServer.FreePort();
        string directory = Directory.CreateTempSubdirectory("wpfstudio-mcp-cwd-").FullName, before = Environment.CurrentDirectory;
        await File.WriteAllTextAsync(Path.Combine(directory, "appsettings.json"), $$"""{ "Kestrel": { "Endpoints": { "FromFile": { "Url": "http://127.0.0.1:{{fromFile}}" } } } }""");
        Environment.SetEnvironmentVariable("Kestrel__Endpoints__FromEnvironment__Url", $"http://127.0.0.1:{fromEnvironment}");
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", $"http://127.0.0.1:{fromEnvironment}");
        Environment.CurrentDirectory = directory;
        try
        {
            await using var test = await McpTestServer.StartAsync([new TracingToolProvider(new StubProfiler())]);
            using (var own = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)) await own.ConnectAsync(IPAddress.Loopback, test.Server.Endpoint.Port);
            foreach (int port in new[] { fromEnvironment, fromFile })
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                var error = await Record.ExceptionAsync(() => socket.ConnectAsync(IPAddress.Loopback, port));
                Assert.True(error is SocketException, $"The server also listens on port {port}, which it was not given.");
            }
        }
        finally
        {
            Environment.CurrentDirectory = before;
            Environment.SetEnvironmentVariable("Kestrel__Endpoints__FromEnvironment__Url", null);
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", null);
            Directory.Delete(directory, true);
        }
    }
}
