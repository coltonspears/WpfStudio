using System.Text.Json;
using WpfStudio.Contracts.Debugging;

namespace WpfStudio.Core.Tests;

/// <summary>
/// The optional debug requests against a scripted adapter: what each sends, how its answer is read, and that nothing is
/// sent when the adapter did not advertise the capability.
/// </summary>
public sealed class DebugRequestsTests
{
    /// <summary>The capabilities netcoredbg 3.2.0-1092 answers <c>initialize</c> with (src/protocols/vscodeprotocol.cpp, AddCapabilitiesTo).</summary>
    internal const string NetcoredbgCapabilities = """
        {"supportsConfigurationDoneRequest":true,"supportsFunctionBreakpoints":true,"supportsConditionalBreakpoints":true,"supportTerminateDebuggee":true,
         "supportsSetVariable":true,"supportsSetExpression":true,"supportsTerminateRequest":true,"supportsCancelRequest":true,"supportsExceptionInfoRequest":true,
         "supportsExceptionFilterOptions":true,"exceptionBreakpointFilters":[{"filter":"user-unhandled","label":"user-unhandled"},{"filter":"all","label":"all"}],
         "supportsExceptionOptions":false}
        """;

    [Fact]
    public void NetcoredbgsAnswerReadsAsWhatItImplements()
    {
        var capabilities = DebugCapabilities.Read(Json(NetcoredbgCapabilities));
        Assert.True(capabilities.IsKnown);
        Assert.True(capabilities.SetVariable && capabilities.SetExpression && capabilities.FunctionBreakpoints && capabilities.ExceptionInfo && capabilities.ExceptionFilterOptions);
        Assert.False(capabilities.GotoTargets || capabilities.RestartRequest || capabilities.StepInTargets || capabilities.DataBreakpoints || capabilities.TerminateThreads);
        Assert.True(capabilities.HasExceptionFilter("all") && capabilities.HasExceptionFilter("user-unhandled"));
    }

    [Fact]
    public void AnAdapterThatSaysNothingIsAskedForNothingOptional()
    {
        Assert.False(DebugCapabilities.Read(default).IsKnown);
        Assert.False(DebugCapabilities.Read(Json("[]")).IsKnown);
        var empty = DebugCapabilities.Read(Json("{}"));
        Assert.True(empty.IsKnown);
        Assert.False(empty.SetVariable || empty.SetExpression || empty.FunctionBreakpoints);
        Assert.Empty(empty.ExceptionFilters);
        // Only a JSON true turns a capability on.
        Assert.False(DebugCapabilities.Read(Json("""{"supportsSetVariable":"true","supportsSetExpression":1}""")).SetVariable);
    }

    [Fact]
    public void ACapabilitiesEventChangesOnlyWhatItNames()
    {
        var capabilities = DebugCapabilities.Read(Json("""{"supportsSetVariable":true,"exceptionBreakpointFilters":[{"filter":"all","label":"All"}]}"""));
        var changed = capabilities.With(Json("""{"capabilities":{"supportsSetExpression":true,"supportsSetVariable":false}}"""));
        Assert.False(changed.SetVariable);
        Assert.True(changed.SetExpression);
        Assert.Equal([new DebugExceptionFilter("all", "All")], changed.ExceptionFilters);
    }

    [Fact]
    public async Task SetVariableSendsTheContainerNameAndValueAndReadsTheNewValue()
    {
        var adapter = new ScriptedAdapter(NetcoredbgCapabilities) { ["setVariable"] = """{"value":"7"}""" };
        var value = await adapter.Requests.SetVariableAsync(1000, "count", "3 + 4");
        Assert.Equal(new DebugValue("7", "", 0), value);
        var (command, arguments) = Assert.Single(adapter.Sent);
        Assert.Equal("setVariable", command);
        Assert.Equal("""{"variablesReference":1000,"name":"count","value":"3 \u002B 4"}""", arguments);
    }

    [Fact]
    public async Task SetExpressionSendsTheFrame()
    {
        var adapter = new ScriptedAdapter(NetcoredbgCapabilities) { ["setExpression"] = """{"value":"\"done\"","type":"string"}""" };
        var value = await adapter.Requests.SetExpressionAsync("order.State", "\"done\"", 4);
        Assert.Equal("\"done\"", value.Value);
        Assert.Equal("string", value.Type);
        Assert.Equal(("setExpression", """{"expression":"order.State","value":"\u0022done\u0022","frameId":4}"""), Assert.Single(adapter.Sent));
    }

    [Fact]
    public async Task ARefusedAssignmentThrowsTheAdaptersMessage()
    {
        var adapter = new ScriptedAdapter(NetcoredbgCapabilities) { Refusal = "error CS0029: Cannot implicitly convert type 'string' to 'int'" };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => adapter.Requests.SetVariableAsync(1000, "count", "\"x\""));
        Assert.Contains("CS0029", error.Message);
    }

    [Fact]
    public async Task NothingIsSentWithoutTheCapability()
    {
        var adapter = new ScriptedAdapter("""{"supportsConfigurationDoneRequest":true}""");
        Assert.Equal(DebugRequests.NoSetVariable, (await Assert.ThrowsAsync<DebugCapabilityException>(() => adapter.Requests.SetVariableAsync(1, "a", "1"))).Message);
        Assert.Equal(DebugRequests.NoSetExpression, (await Assert.ThrowsAsync<DebugCapabilityException>(() => adapter.Requests.SetExpressionAsync("a", "1", 1))).Message);
        await Assert.ThrowsAsync<DebugCapabilityException>(() => adapter.Requests.SetFunctionBreakpointsAsync([new("Save")]));
        Assert.Empty(adapter.Sent);
        // Before any session nothing is known either.
        var unknown = new ScriptedAdapter(null);
        await Assert.ThrowsAsync<DebugCapabilityException>(() => unknown.Requests.SetVariableAsync(1, "a", "1"));
        Assert.Empty(unknown.Sent);
    }

    [Fact]
    public async Task FunctionBreakpointsSendTheEnabledOnesAndReadTheAnswersInOrder()
    {
        var adapter = new ScriptedAdapter(NetcoredbgCapabilities)
        {
            ["setFunctionBreakpoints"] = """{"breakpoints":[{"id":3,"line":12,"verified":true},{"id":4,"line":0,"verified":false,"message":"The breakpoint is pending and will be resolved when debugging starts."}]}"""
        };
        var answers = await adapter.Requests.SetFunctionBreakpointsAsync([new("Order.Save", "total > 10"), new("Skipped", Enabled: false), new("App.dll!Load", " ")]);
        Assert.Equal([new FunctionBreakpointAnswer(3, true, null), new FunctionBreakpointAnswer(4, false, "The breakpoint is pending and will be resolved when debugging starts.")], answers);
        Assert.Equal(("setFunctionBreakpoints", """{"breakpoints":[{"name":"Order.Save","condition":"total \u003E 10"},{"name":"App.dll!Load"}]}"""), Assert.Single(adapter.Sent));
    }

    [Fact]
    public async Task AnAnswerWithoutBreakpointsReadsAsNone()
    {
        var adapter = new ScriptedAdapter(NetcoredbgCapabilities);
        Assert.Empty(await adapter.Requests.SetFunctionBreakpointsAsync([new("Save")]));
    }

    [Fact]
    public async Task EvaluateAsksInTheGivenContext()
    {
        var adapter = new ScriptedAdapter(null) { ["evaluate"] = """{"result":"{List}","type":"List<int>","variablesReference":12}""" };
        Assert.Equal(new DebugValue("{List}", "List<int>", 12), await adapter.Requests.EvaluateAsync("items", 3, "repl"));
        Assert.Equal(("evaluate", """{"expression":"items","frameId":3,"context":"repl"}"""), Assert.Single(adapter.Sent));
    }

    internal static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

    /// <summary>Answers requests from a script and records each one as the adapter would receive it.</summary>
    internal sealed class ScriptedAdapter : Dictionary<string, string>
    {
        private readonly DebugCapabilities capabilities;

        public ScriptedAdapter(string? capabilities)
        {
            this.capabilities = capabilities is null ? DebugCapabilities.None : DebugCapabilities.Read(Json(capabilities));
            Requests = new(SendAsync, () => this.capabilities);
        }

        public DebugRequests Requests { get; }
        public List<(string Command, string Arguments)> Sent { get; } = [];
        /// <summary>When set, every request is refused with this message, as a failed response is.</summary>
        public string? Refusal { get; init; }

        private Task<JsonElement> SendAsync(string command, object? arguments, CancellationToken cancellationToken)
        {
            Sent.Add((command, JsonSerializer.Serialize(arguments)));
            if (Refusal is not null) return Task.FromException<JsonElement>(new InvalidOperationException(Refusal));
            return Task.FromResult(TryGetValue(command, out var body) ? Json(body) : default);
        }
    }
}
