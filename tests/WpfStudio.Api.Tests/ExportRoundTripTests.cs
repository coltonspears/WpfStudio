using WpfStudio.Api.Import;
using WpfStudio.Api.Models;

namespace WpfStudio.Api.Tests;

/// <summary>What the exporters write comes back in when the same file is imported.</summary>
public sealed class ExportRoundTripTests
{
    private static ResponseTest Test(TestSubject subject, TestOperator op, string target = "", string expected = "", bool enabled = true) =>
        new() { Subject = subject, Operator = op, Target = target, Expected = expected, Enabled = enabled };

    [Fact]
    public void EveryTestAndCaptureAPostmanScriptIsWrittenWithReadsBackTheSameTurnedOffOnesIncluded()
    {
        var request = new ApiRequest
        {
            Tests =
            [
                Test(TestSubject.Status, TestOperator.Equals, expected: "200"),
                Test(TestSubject.Status, TestOperator.NotEquals, expected: "500"),
                Test(TestSubject.Status, TestOperator.IsSuccess),
                Test(TestSubject.Status, TestOperator.LessThan, expected: "400"),
                Test(TestSubject.Status, TestOperator.OneOf, expected: "200, 201"),
                Test(TestSubject.ResponseTime, TestOperator.LessThan, expected: "800"),
                Test(TestSubject.Header, TestOperator.Exists, "X-A"),
                Test(TestSubject.Header, TestOperator.NotExists, "X-B"),
                Test(TestSubject.Header, TestOperator.Equals, "Content-Type", "application/json"),
                Test(TestSubject.Header, TestOperator.Contains, "Content-Type", "json"),
                Test(TestSubject.Body, TestOperator.Contains, expected: "ok"),
                Test(TestSubject.Body, TestOperator.NotContains, expected: "error"),
                Test(TestSubject.JsonValue, TestOperator.Exists, "$.a"),
                Test(TestSubject.JsonValue, TestOperator.NotExists, "$.b"),
                Test(TestSubject.JsonValue, TestOperator.Equals, "$.c", "7"),
                Test(TestSubject.JsonValue, TestOperator.NotEquals, "$.d", "x"),
                Test(TestSubject.JsonValue, TestOperator.Contains, "$.e", "y"),
                Test(TestSubject.JsonValue, TestOperator.HasType, "$.f", "string"),
                Test(TestSubject.JsonValue, TestOperator.HasLength, "$.g", "2"),
                Test(TestSubject.JsonValue, TestOperator.GreaterThan, "$.h", "1"),
                Test(TestSubject.JsonValue, TestOperator.LessThan, "$.i", "9"),
                Test(TestSubject.Status, TestOperator.Equals, expected: "201", enabled: false),
                Test(TestSubject.JsonValue, TestOperator.Exists, "$.z", enabled: false),
            ],
            Captures =
            [
                new ResponseCapture { Variable = "id", Source = CaptureSource.JsonValue, Expression = "$.id" },
                new ResponseCapture { Variable = "next", Source = CaptureSource.Header, Expression = "Location" },
                new ResponseCapture { Variable = "page", Source = CaptureSource.Body },
                new ResponseCapture { Variable = "code", Source = CaptureSource.Status },
                new ResponseCapture { Variable = "old", Source = CaptureSource.JsonValue, Expression = "$.x", Enabled = false },
            ],
        };

        var back = new ApiRequest();
        var outcome = PostmanScripts.Read(string.Join("\n", PostmanScripts.Write(request)), back);

        Assert.Equal(request.Tests.Select(test => (test.Subject, test.Operator, test.Target, test.Expected, test.Enabled)), back.Tests.Select(test => (test.Subject, test.Operator, test.Target, test.Expected, test.Enabled)));
        Assert.Equal(request.Captures.Select(capture => (capture.Variable, capture.Source, capture.Expression, capture.Enabled)), back.Captures.Select(capture => (capture.Variable, capture.Source, capture.Expression, capture.Enabled)));
        Assert.Equal(outcome.Total, outcome.Recognized);
    }

    [Fact]
    public void AnHttpExportKeepsRequestNamesAndCapturesWhenItIsImportedAgain()
    {
        var collection = new ApiCollection
        {
            Name = "Shop",
            Folders = [new ApiFolder { Name = "Orders", Requests = [new ApiRequest { Name = "Get order", Url = "https://shop/orders/1", Captures = [new ResponseCapture { Variable = "orderId", Expression = "$.id" }, new ResponseCapture { Variable = "where", Source = CaptureSource.Header, Expression = "Location" }] }] }],
            Requests = [new ApiRequest { Name = "List items", Url = "https://shop/items?total={{Getorder.response.body.$.total}}" }],
        };

        var (back, warnings) = HttpFile.Import(HttpFile.Export(collection), "shop.http");

        Assert.Equal(["Get order", "List items"], back.Requests.Select(request => request.Name));
        Assert.Equal([("orderId", CaptureSource.JsonValue, "$.id"), ("where", CaptureSource.Header, "Location"), ("Getorder.response.body.$.total", CaptureSource.JsonValue, "$.total")],
            back.Requests[0].Captures.Select(capture => (capture.Variable, capture.Source, capture.Expression)));
        Assert.Empty(warnings);
    }

    [Theory]
    [InlineData("jwt", true)]
    [InlineData("authHeader", true)]
    [InlineData("bearer", true)]
    [InlineData("signingKey", true)]
    [InlineData("signature", true)]
    [InlineData("accessToken", true)]
    [InlineData("orderId", false)]
    [InlineData("page", false)]
    public void ANameThatSaysItHoldsACredentialLooksSecret(string name, bool secret) => Assert.Equal(secret, PostmanScripts.LooksSecret(name));
}
