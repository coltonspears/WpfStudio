using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Connections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

namespace WpfStudio.Mcp;

/// <summary>
/// The IDE as a Model Context Protocol server: Streamable HTTP on the loopback interface, for agents running on this
/// machine. It serves until disposed.
/// </summary>
public sealed class StudioMcpServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private StudioMcpServer(WebApplication app, StudioMcpOptions options, IReadOnlyList<string> tools)
    {
        (_app, Options, ToolNames) = (app, options, tools);
    }

    public StudioMcpOptions Options { get; }
    public Uri Endpoint => Options.Endpoint;
    /// <summary>The tools offered with these options, in the order clients see them.</summary>
    public IReadOnlyList<string> ToolNames { get; }

    /// <exception cref="InvalidOperationException">The port is taken, or two providers offer a tool of the same name.</exception>
    public static async Task<StudioMcpServer> StartAsync(StudioMcpOptions options, IEnumerable<IMcpToolProvider> providers, McpActivityLog? activity = null,
        ILoggerProvider? logging = null, CancellationToken cancellationToken = default, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        if (options.Token.Length < 32) throw new ArgumentException("The token is too short to be a secret.");
        if (options.Port is < 1024 or > 65535) throw new ArgumentException($"{options.Port} is not a usable port. Choose one between 1024 and 65535.");
        var offered = new List<StudioMcpTool>();
        var instructions = new StringBuilder(Preamble);
        foreach (var provider in providers)
        {
            var tools = provider.CreateTools(options).Where(t => options.Allows(t.Access)).ToArray();
            if (tools.Length == 0) continue;
            foreach (var tool in tools)
                if (offered.Any(o => o.Tool.ProtocolTool.Name == tool.Tool.ProtocolTool.Name)) throw new InvalidOperationException($"Two tools are named '{tool.Tool.ProtocolTool.Name}'.");
                else offered.Add(tool);
            if (provider.Instructions is { Length: > 0 } text) instructions.Append("\n\n## ").Append(provider.Title).Append('\n').Append(text);
        }

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ApplicationName = typeof(StudioMcpServer).Assembly.GetName().Name, ContentRootPath = AppContext.BaseDirectory });
        // The builder has by now read the environment and any appsettings.json, and Kestrel also listens wherever a
        // Kestrel:Endpoints entry among them says. The IDE is not a web application to be configured from outside:
        // this server listens where its options say and nowhere else.
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        if (logging is not null) builder.Logging.AddProvider(logging);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            // The loopback interface only: nothing on the network can connect, whatever the firewall says.
            kestrel.Listen(IPAddress.Loopback, options.Port);
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = 4 * 1024 * 1024;
            kestrel.Limits.MaxConcurrentConnections = 64;
        });
        builder.Services.AddSingleton(options);
        builder.Services
            .AddMcpServer(server =>
            {
                server.ServerInfo = new Implementation { Name = "wpfstudio", Title = "WpfStudio", Version = options.Version };
                server.ServerInstructions = instructions.ToString();
            })
            // No sessions: every request stands alone, which is what the 2026-07-28 revision of the protocol expects and
            // what clients of earlier revisions are served with as well. Nothing here needs to call a client back.
            .WithHttpTransport(transport => transport.SessionMode = HttpServerSessionMode.Stateless)
            .WithTools(offered.Select(t => t.Tool))
            .WithRequestFilters(filters => filters.AddCallToolFilter(next => async (request, token) =>
            {
                string tool = request.Params?.Name ?? "";
                string client = request.Server.ClientInfo is { } info ? $"{info.Name} {info.Version}".Trim() : "";
                var startedAt = time.GetTimestamp();
                try
                {
                    var result = await next(request, token).ConfigureAwait(false);
                    activity?.Add(new(time.GetLocalNow(), tool, client, time.GetElapsedTime(startedAt).TotalMilliseconds, result.IsError == true ? ErrorText(result) : null));
                    return result;
                }
                // What went wrong and what to do about it is the one thing a model can act on, so the IDE's own
                // messages reach it. Anything else is a defect, and gets the protocol's generic answer.
                catch (Exception ex) when (ToolError.IsExpected(ex) && !(ex is OperationCanceledException && token.IsCancellationRequested))
                {
                    activity?.Add(new(time.GetLocalNow(), tool, client, time.GetElapsedTime(startedAt).TotalMilliseconds, ex.Message));
                    return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = ex.Message }] };
                }
                catch (Exception ex)
                {
                    activity?.Add(new(time.GetLocalNow(), tool, client, time.GetElapsedTime(startedAt).TotalMilliseconds, ex is OperationCanceledException ? "Cancelled." : ex.GetType().Name));
                    throw;
                }
            }));

        var app = builder.Build();
        var guard = new McpAccessGuard(options);
        app.Use(guard.InvokeAsync);
        app.MapMcp(StudioMcpOptions.EndpointPath);
        try
        {
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is AddressInUseException || ex is IOException { InnerException: AddressInUseException or SocketException })
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw new InvalidOperationException($"Port {options.Port} is in use by another program. Choose another port for the MCP server, then update the address in your agent's configuration.", ex);
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return new(app, options, [.. offered.Select(t => t.Tool.ProtocolTool.Name)]);
    }

    /// <summary>Stops listening. Calls in flight get a few seconds to finish.</summary>
    public async ValueTask DisposeAsync()
    {
        using var grace = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            await _app.StopAsync(grace.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { }
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    private static string ErrorText(CallToolResult result) => result.Content.OfType<TextContentBlock>().FirstOrDefault()?.Text ?? "The tool reported an error.";

    private const string Preamble =
        """
        WpfStudio is a desktop IDE for .NET and WPF applications, running on the user's machine. These tools act on that running IDE: what you start, open or select here, the user sees there, and what the user recorded there, you can read here.

        Conventions shared by every tool:
        - Results are bounded. When a result says it was truncated or gives a next offset, ask again with a narrower filter or the next page instead of assuming you saw everything.
        - Ids (session, recording, node, frame, event) come from earlier results. Do not invent them; list first when you have none.
        - An error result says what was wrong and what to do next. Read it before retrying.
        """;
}

/// <summary>Which failures are the caller's to act on.</summary>
internal static class ToolError
{
    public static bool IsExpected(Exception ex) => ex is McpException and not McpProtocolException or InvalidOperationException or ArgumentException or IOException or InvalidDataException or TimeoutException or UnauthorizedAccessException or OperationCanceledException;
}
