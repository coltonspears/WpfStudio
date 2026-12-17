using WpfStudio.Api.Export;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

/// <summary>An export says what it did not carry over.</summary>
public sealed class ExportNotesTests
{
    private static ApiCollection Collection() => new()
    {
        Name = "Shop",
        Description = "Pets",
        Requests =
        [
            new ApiRequest
            {
                Name = "Find", Url = "https://shop/pets", BodyMode = BodyMode.Text, Body = "line one\r\nline two",
                Query = [new("page", "2", enabled: false)],
                Settings = new RequestSettings { TimeoutSeconds = 30, UseCookies = false },
                Proxy = new ProxyOverride { Mode = ProxyOverrideMode.None },
                Tests = [new ResponseTest { Subject = TestSubject.Body, Operator = TestOperator.Matches, Expected = "ok.*" }, new ResponseTest { Expected = "200" }],
                Captures = [new ResponseCapture { Variable = "word", Source = CaptureSource.Regex, Expression = "(\\w+)" }],
            },
        ],
    };

    [Fact]
    public void APostmanExportNamesWhatItDidNotCarryOver()
    {
        var notes = ExportNotes.Postman(Collection());

        Assert.Equal(["2 tests or captures with no Postman equivalent, written as comments", "request timeouts", "the setting to send no cookies", "proxy settings"], notes);
        var status = ExportNotes.Status("Shop", "a Postman collection", notes);
        Assert.StartsWith("Exported Shop as a Postman collection. Not carried over: 2 tests or captures", status, StringComparison.Ordinal);
        Assert.EndsWith("Header values, query, body and non-secret variables are exported as written; typed-in credentials, OAuth tokens and secret variable values were left out.", status, StringComparison.Ordinal);
    }

    [Fact]
    public void AnHttpExportNamesWhatItDidNotCarryOver()
    {
        var notes = ExportNotes.Http(Collection());

        Assert.Equal(["2 tests", "turned-off headers, query and form rows", "descriptions", "request timeouts", "the setting to send no cookies", "proxy settings", "Windows line endings in bodies (written as plain line feeds)"], notes);
        Assert.Empty(ExportNotes.Http(new ApiCollection { Requests = [new ApiRequest { Url = "https://shop" }] }));
    }
}
