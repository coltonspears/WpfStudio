using System.Text.Json;
using WpfStudio.Contracts.Debugging;
using static WpfStudio.Core.Tests.DebugRequestsTests;

namespace WpfStudio.Core.Tests;

/// <summary>Exception settings: what each adapter is asked for, how they are kept, and the exception a stop reports.</summary>
public sealed class ExceptionBreakSettingsTests
{
    private static readonly DebugCapabilities Netcoredbg = DebugCapabilities.Read(Json(NetcoredbgCapabilities));
    private static readonly DebugCapabilities FiltersOnly = DebugCapabilities.Read(Json("""{"exceptionBreakpointFilters":[{"filter":"all","label":"All"},{"filter":"user-unhandled","label":"User-Unhandled"}]}"""));

    [Fact]
    public void TheDefaultsAskForWhatTheDebuggerAlwaysSent()
    {
        var request = ExceptionBreakSettings.Default.ToRequest(DebugCapabilities.None);
        Assert.Equal(["user-unhandled"], request.Filters);
        Assert.Empty(request.FilterOptions);
        Assert.Equal("", request.Note);
        Assert.Equal(["all", "user-unhandled"], (ExceptionBreakSettings.Default with { BreakWhenThrown = true }).ToRequest(DebugCapabilities.None).Filters);
        Assert.Equal(["user-unhandled"], ExceptionBreakSettings.Default.ToRequest(Netcoredbg).Filters);
    }

    [Fact]
    public void ListedTypesBecomeAConditionWhereTheAdapterTakesOne()
    {
        var only = new ExceptionBreakSettings { BreakWhenThrown = true, ThrownScope = ThrownExceptionScope.OnlyListed, Types = ["System.NullReferenceException", " global::System.IO.IOException "] };
        var request = only.ToRequest(Netcoredbg);
        Assert.Equal(["user-unhandled"], request.Filters);
        Assert.Equal([new ExceptionFilterOption("all", "System.NullReferenceException System.IO.IOException")], request.FilterOptions);
        Assert.Equal("", request.Note);
        var allBut = (only with { ThrownScope = ThrownExceptionScope.AllButListed }).ToRequest(Netcoredbg);
        Assert.Equal("!System.NullReferenceException System.IO.IOException", Assert.Single(allBut.FilterOptions).Condition);
    }

    [Fact]
    public void AnAdapterWithoutConditionsStopsOnEveryThrownExceptionAndSaysSo()
    {
        var only = new ExceptionBreakSettings { BreakWhenThrown = true, ThrownScope = ThrownExceptionScope.OnlyListed, Types = ["System.NullReferenceException"] };
        var request = only.ToRequest(FiltersOnly);
        Assert.Equal(["all", "user-unhandled"], request.Filters);
        Assert.Empty(request.FilterOptions);
        Assert.Contains("every thrown exception", request.Note);
        Assert.Contains("every thrown exception", only.ToRequest(DebugCapabilities.None).Note);
    }

    [Fact]
    public void OnlyListedWithNothingListedStopsOnNoThrownException()
    {
        var request = new ExceptionBreakSettings { BreakWhenThrown = true, ThrownScope = ThrownExceptionScope.OnlyListed, BreakWhenUserUnhandled = false }.ToRequest(Netcoredbg);
        Assert.Empty(request.Filters);
        Assert.Empty(request.FilterOptions);
        // "All but" nothing is every type.
        Assert.Equal(["all"], new ExceptionBreakSettings { BreakWhenThrown = true, ThrownScope = ThrownExceptionScope.AllButListed, BreakWhenUserUnhandled = false }.ToRequest(Netcoredbg).Filters);
    }

    [Fact]
    public void FiltersTheAdapterDidNotNameAreNotSent()
    {
        var thrownOnly = DebugCapabilities.Read(Json("""{"exceptionBreakpointFilters":[{"filter":"all","label":"All"}]}"""));
        var request = new ExceptionBreakSettings { BreakWhenThrown = true }.ToRequest(thrownOnly);
        Assert.Equal(["all"], request.Filters);
        Assert.Contains("unhandled", request.Note);
    }

    [Theory]
    [InlineData("System.InvalidOperationException", "System.InvalidOperationException")]
    [InlineData("  global::System.Windows.Markup.XamlParseException ", "System.Windows.Markup.XamlParseException")]
    [InlineData("Outer+Inner", "Outer+Inner")]
    [InlineData("List`1", "List`1")]
    [InlineData("", null)]
    [InlineData("System.IO.IOException System.Exception", null)]
    [InlineData("!System.Exception", null)]
    [InlineData("System..Exception", null)]
    [InlineData(".Exception", null)]
    [InlineData("1Exception", null)]
    [InlineData("System.Exception,", null)]
    public void TypeNamesAreCheckedBeforeTheyReachTheCondition(string text, string? expected) => Assert.Equal(expected, ExceptionBreakSettings.NormalizeType(text));

    [Fact]
    public void SettingsRoundTripAsTheyAreSavedWithTheWorkspace()
    {
        var settings = new ExceptionBreakSettings { BreakWhenThrown = true, ThrownScope = ThrownExceptionScope.AllButListed, Types = ["System.OperationCanceledException", "bad name", "System.OperationCanceledException"], BreakWhenUserUnhandled = false };
        var text = JsonSerializer.Serialize(settings);
        Assert.Contains("\"AllButListed\"", text);
        var read = JsonSerializer.Deserialize<ExceptionBreakSettings>(text)!.Normalized();
        Assert.True(read.BreakWhenThrown);
        Assert.False(read.BreakWhenUserUnhandled);
        Assert.Equal(ThrownExceptionScope.AllButListed, read.ThrownScope);
        Assert.Equal(["System.OperationCanceledException"], read.Types);
        // A file written before a setting existed keeps that setting's default.
        Assert.True(JsonSerializer.Deserialize<ExceptionBreakSettings>("{}")!.BreakWhenUserUnhandled);
    }

    [Fact]
    public async Task TheRequestCarriesFilterOptionsOnlyWhenThereAreSome()
    {
        var adapter = new ScriptedAdapter(NetcoredbgCapabilities);
        await adapter.Requests.SetExceptionBreakpointsAsync(ExceptionBreakSettings.Default);
        await adapter.Requests.SetExceptionBreakpointsAsync(new ExceptionBreakSettings { BreakWhenThrown = true, ThrownScope = ThrownExceptionScope.OnlyListed, Types = ["System.InvalidCastException"] });
        Assert.Equal(
        [
            ("setExceptionBreakpoints", """{"filters":["user-unhandled"]}"""),
            ("setExceptionBreakpoints", """{"filters":["user-unhandled"],"filterOptions":[{"filterId":"all","condition":"System.InvalidCastException"}]}""")
        ], adapter.Sent);
    }

    [Fact]
    public void AnExceptionStopReadsItsTypeMessageAndInnerExceptions()
    {
        // The shape netcoredbg answers exceptionInfo with (FormJsonForExceptionDetails): one inner exception in an array.
        var report = DebugExceptionReport.Read(Json("""
            {"exceptionId":"CLR/System.InvalidOperationException","description":"Exception thrown: 'System.InvalidOperationException' in App.dll","breakMode":"userUnhandled",
             "details":{"typeName":"InvalidOperationException","fullTypeName":"System.InvalidOperationException","message":"Save failed","stackTrace":"   at App.Order.Save()","source":"App",
                        "innerException":[{"typeName":"IOException","fullTypeName":"System.IO.IOException","message":"Disk full","stackTrace":"","source":""}]}}
            """));
        Assert.Equal("System.InvalidOperationException", report.Type);
        Assert.Equal("Save failed", report.Message);
        Assert.Equal("   at App.Order.Save()", report.StackTrace);
        Assert.Equal("Not handled in your code", report.Reason);
        Assert.Equal("System.IO.IOException: Disk full", Assert.Single(report.InnerExceptions).Headline);
    }

    [Fact]
    public void AnExceptionWithoutDetailsFallsBackToItsId()
    {
        var report = DebugExceptionReport.Read(Json("""{"exceptionId":"CLR/System.Exception","description":"boom"}"""));
        Assert.Equal("System.Exception", report.Type);
        Assert.Equal("", report.Message);
        Assert.Empty(report.InnerExceptions);
        Assert.Equal("", report.Reason);
        Assert.Equal("", DebugExceptionReport.Read(Json("[1]")).Type);
    }
}
