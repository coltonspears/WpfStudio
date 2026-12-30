using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.Api.Testing;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The parts of a request tab on their own, and what the tab does when one of them is edited. The parts say so on a
/// messenger of the tab's own, where a mistake raises no error: a tab that does not listen simply misses the edit.
/// </summary>
public sealed class ApiRequestEditorsTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiRequestEditorsTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private readonly ApiClientViewModel _client;

    public ApiRequestEditorsTests() => _client = NewClient();

    public static TheoryData<string, Action<ApiRequestTabViewModel>> Edits => new()
    {
        { "name", tab => tab.Name = "x" },
        { "method", tab => tab.Method = "PUT" },
        { "address", tab => tab.Address.Text = "https://api.example.com" },
        { "query", tab => tab.Address.Query.Rows[0].Key = "x" },
        { "path parameter", tab => tab.Address.PathParameters.Rows[0].Value = "x" },
        { "header", tab => tab.Headers.Rows[0].Description = "x" },
        { "kind of sign-in", tab => tab.Auth.Kind = AuthKind.Bearer },
        { "bearer token", tab => tab.Auth.Token = "x" },
        { "OAuth scopes", tab => tab.Auth.OAuth.Scopes = "x" },
        { "proxy", tab => tab.Proxy.Mode = ProxyOverrideMode.None },
        { "proxy's address", tab => tab.Proxy.Address = "x" },
        { "added test", tab => tab.Checks.AddTestCommand.Execute(null) },
        { "added capture", tab => tab.Checks.AddCaptureCommand.Execute(null) },
        { "kind of body", tab => tab.Body.Mode = BodyMode.Json },
        { "body text", tab => tab.Body.Text = "x" },
        { "body file", tab => tab.Body.FilePath = "x" },
        { "form", tab => tab.Body.Form.Rows[0].Key = "x" },
        { "GraphQL variables", tab => tab.Body.GraphQLVariables = "{}" },
        { "GraphQL operation", tab => tab.Body.GraphQLOperation = "x" },
        { "gRPC deadline", tab => tab.Body.Grpc.DeadlineText = "3" },
        { "gRPC reflection", tab => tab.Body.Grpc.UseReflection = true },
        { "timeout", tab => tab.Settings.TimeoutSeconds = 5 },
        { "redirects", tab => tab.Settings.ShouldFollowRedirects = false },
        { "certificates", tab => tab.Settings.ShouldVerifyCertificates = false },
        { "cookies", tab => tab.Settings.ShouldUseCookies = false },
        { "notes", tab => tab.Settings.Description = "x" },
    };

    public Task InitializeAsync() => _client.InitializeAsync();

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void ReadTypedQueryKeepsDescriptionsAndDisabledRows()
    {
        KeyValue[] rows =
        [
            new() { Key = "limit", Value = "5", Description = "Page size" },
            new() { Key = "tag", Value = "dog", Description = "Not sent now", Enabled = false },
            new() { Key = "gone", Value = "1", Description = "No longer in the address" },
        ];

        var read = RequestAddress.Read("https://api.example.com/pets?limit=9&tag=cat", rows, []);

        Assert.Equal("https://api.example.com/pets", read.Address);
        Assert.Equal(
            [("limit", "9", "Page size", true), ("tag", "cat", "", true), ("tag", "dog", "Not sent now", false)],
            read.Query.Select(row => (row.Key, row.Value, row.Description, row.Enabled)));
    }

    [Fact]
    public void ReadTypedPathKeepsValuesOfRemainingParameters()
    {
        KeyValue[] existing = [new() { Key = "petId", Value = "42" }, new() { Key = "old", Value = "x" }];

        var read = RequestAddress.Read("https://api.example.com/pets/{petId}/toys/{toyId}", [], existing);

        Assert.Empty(read.Query);
        Assert.Equal([("petId", "42"), ("toyId", "")], read.PathParameters.Select(row => (row.Key, row.Value)));
    }

    [Theory]
    [InlineData("$.name", TestOperator.Equals, "Rex")]
    [InlineData("$.age", TestOperator.Equals, "3")]
    [InlineData("$.tags", TestOperator.HasType, "array")]
    [InlineData("$.owner", TestOperator.HasType, "object")]
    [InlineData("$.story", TestOperator.Exists, "")]
    public void TestForValueOfTheResponseExpectsWhatItIsNow(string path, TestOperator expected, string value)
    {
        var test = JsonNodeChecks.TestFor(NodeAt(path));

        Assert.Equal((TestSubject.JsonValue, path, expected, value), (test.Subject, test.Target, test.Operator, test.Expected));
    }

    [Theory]
    [InlineData("$.name", "name")]
    [InlineData("$", "value")]
    [InlineData("$.tags[0]", "value")]
    public void SuggestVariableValueOfTheResponseIsNamedAfterItsProperty(string path, string expected) =>
        Assert.Equal(expected, JsonNodeChecks.SuggestVariable(NodeAt(path)));

    [Fact]
    public void ToModelLoadedSettingsAreAsSaved()
    {
        var settings = new RequestSettingsViewModel(new WeakReferenceMessenger());
        settings.Load(
            new RequestSettings
            {
                TimeoutSeconds = 7,
                FollowRedirects = false,
                VerifyCertificates = false,
                UseCookies = false,
            },
            "What it is for");

        var saved = settings.ToModel();

        Assert.Equal("What it is for", settings.Description);
        Assert.Equal(
            (7, false, false, false),
            (saved.TimeoutSeconds, saved.FollowRedirects, saved.VerifyCertificates, saved.UseCookies));
    }

    [Fact]
    public void ToModelNegativeTimeoutIsZero()
    {
        var settings = new RequestSettingsViewModel(new WeakReferenceMessenger()) { TimeoutSeconds = -1 };

        Assert.Equal(0, settings.ToModel().TimeoutSeconds);
    }

    [Fact]
    public void LoadBodyOfAnyKindIsNoEdit()
    {
        var tab = NewSavedRequest();

        tab.Body.Load(new ApiRequest
        {
            BodyMode = BodyMode.Grpc,
            Body = """{ "id": 1 }""",
            Form = [new KeyValue { Key = "a", Value = "b" }],
            GraphQLOperation = "First",
            Grpc = new GrpcRequestSettings { Service = "demo.Greeter", Method = "SayHello", DeadlineSeconds = 3 },
        });

        Assert.Equal((false, "GET"), (tab.IsDirty, tab.Method));
        Assert.True(tab.Body.IsGrpc);
        Assert.Equal("demo.Greeter", tab.Body.Grpc.SelectedService);
        Assert.Equal("a", Assert.Single(tab.Body.Form.ToModels()).Key);
    }

    [Fact]
    public void FormatValidJsonIndentsIt()
    {
        var body = NewRequest().Body;
        body.Mode = BodyMode.Json;
        body.Text = """{"a":1,}""";

        body.FormatCommand.Execute(null);

        Assert.Equal("{\n  \"a\": 1\n}", body.Text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void FormatInvalidJsonLeavesItAndSaysWhy()
    {
        var body = NewRequest().Body;
        body.Mode = BodyMode.Json;
        body.Text = "{ nope";

        body.FormatCommand.Execute(null);

        Assert.Equal("{ nope", body.Text);
        Assert.StartsWith("The body is not valid JSON: ", _client.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatGraphQLIndentsOnlyTheVariables()
    {
        var body = NewRequest().Body;
        body.Mode = BodyMode.GraphQL;
        body.Text = "{ version }";
        body.GraphQLVariables = """{"first":10}""";

        body.FormatCommand.Execute(null);

        Assert.Equal("{ version }", body.Text);
        Assert.Equal("{\n  \"first\": 10\n}", body.GraphQLVariables.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void FormatInvalidVariablesSaysWhy()
    {
        var body = NewRequest().Body;
        body.Mode = BodyMode.GraphQL;
        body.GraphQLVariables = "nope";

        body.FormatCommand.Execute(null);

        Assert.StartsWith("The variables are not valid JSON: ", _client.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void FormatPlainTextLeavesIt()
    {
        var body = NewRequest().Body;
        body.Mode = BodyMode.Text;
        body.Text = """{"a":1}""";

        body.FormatCommand.Execute(null);

        Assert.Equal("""{"a":1}""", body.Text);
    }

    [Fact]
    public void GraphQLAskedForTwiceIsTheSameEditor()
    {
        var body = NewRequest().Body;

        Assert.Same(body.GraphQL, body.GraphQL);
    }

    [Theory]
    [MemberData(nameof(Edits))]
    public void EditOfAnyPartIsAnUnsavedChange(string part, Action<ApiRequestTabViewModel> edit)
    {
        var tab = NewSavedRequest();

        edit(tab);

        Assert.True(tab.IsDirty, part);
    }

    [Fact]
    public void IsDirtyWhatIsWorkedOutOrShownIsNoEdit()
    {
        var tab = NewRequest();
        tab.Checks.Add(new ResponseTest { Subject = TestSubject.Status, Expected = "200" });
        tab.IsDirty = false;

        tab.Proxy.Effective = "x";
        tab.Auth.RefreshStatus();
        tab.Auth.TokenRenewed(new OAuthToken { AccessToken = "x" });
        tab.Checks.Tests[0].State = CheckState.Passed;
        tab.Checks.ShowTargets(new ResponseTargets(["ETag"], []));

        Assert.False(tab.IsDirty);
    }

    [Fact]
    public void EditedTestAfterASendLosesItsResultAndIsAnEdit()
    {
        var tab = NewRequest();
        tab.Checks.Add(new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.OneOf, Expected = "200" });
        var test = tab.Checks.Tests[0];
        test.State = CheckState.Passed;
        tab.IsDirty = false;

        test.Subject = TestSubject.JsonValue;

        Assert.Equal((CheckState.None, true), (test.State, tab.IsDirty));
    }

    [Fact]
    public void EditedTestComparisonNotForItsSubjectGoesBackToOneThatIs()
    {
        var tab = NewRequest();
        tab.Checks.Add(new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.OneOf, Expected = "200" });
        var test = tab.Checks.Tests[0];

        test.Subject = TestSubject.JsonValue;

        Assert.NotEqual(TestOperator.OneOf, test.Operator);
        Assert.Contains(test.Operator, test.Operators.Select(choice => choice.Value));
    }

    [Fact]
    public void EditedCaptureAfterASendLosesItsResultAndIsAnEdit()
    {
        var tab = NewRequest();
        tab.Checks.Add(new ResponseTest { Subject = TestSubject.Status, Expected = "200" });
        tab.Checks.Add(new ResponseCapture { Variable = "token" });
        var capture = tab.Checks.Captures[0];
        capture.State = CheckState.Passed;
        tab.IsDirty = false;

        capture.IsEnabled = false;

        Assert.Equal((CheckState.None, true), (capture.State, tab.IsDirty));
        Assert.Equal("1", tab.Checks.CountLabel);
    }

    [Fact]
    public void EditedTableOtherThanTheQueryLeavesTheAddress()
    {
        var tab = NewRequest();
        // Written back from the table, this would lose the question mark.
        tab.Address.Text = "https://api.example.com/pets?";

        tab.Headers.Rows[0].Key = "Accept";
        tab.Body.Form.Rows[0].Key = "name";

        Assert.Equal("https://api.example.com/pets?", tab.Address.Text);
    }

    [Fact]
    public void EditedQueryNewRowIsWrittenIntoTheAddress()
    {
        var tab = NewRequest();
        tab.Address.Text = "https://api.example.com/pets?";

        tab.Address.Query.Rows[0].Key = "limit";
        tab.Address.Query.Rows[0].Value = "5";

        Assert.Equal("https://api.example.com/pets?limit=5", tab.Address.Text);
    }

    [Fact]
    public void EditedTableLastRowAddsABlankRowOnlyThere()
    {
        var tab = NewRequest();

        tab.Headers.Rows[0].Key = "Accept";

        Assert.Equal(2, tab.Headers.Rows.Count);
        Assert.Single(tab.Address.Query.Rows);
        Assert.Single(tab.Address.PathParameters.Rows);
    }

    [Fact]
    public void RemovedRowWrittenToOnceMoreIsNotHeard()
    {
        var tab = NewRequest();
        var removed = tab.Headers.Rows[0];
        removed.Key = "Accept";
        tab.Headers.RemoveCommand.Execute(removed);
        tab.IsDirty = false;

        // A box that still shows the row can do this.
        removed.Value = "application/json";

        Assert.False(tab.IsDirty);
        Assert.Empty(tab.Headers.ToModels());
    }

    [Fact]
    public void EditInOneTabLeavesTheOthersAlone()
    {
        var first = NewRequest();
        var second = NewRequest();

        second.Settings.TimeoutSeconds = 5;
        second.Address.Query.Rows[0].Key = "limit";
        second.Body.Mode = BodyMode.GraphQL;

        Assert.Equal((true, false), (second.IsDirty, first.IsDirty));
        Assert.Equal(("POST", "GET"), (second.Method, first.Method));
        Assert.Equal("", first.Address.Text);
    }

    [Fact]
    public async Task RestoredTabNextStartIsAsSavedAndHearsItsParts()
    {
        var saved = NewRequest();
        saved.Address.Text = "https://api.example.com/pets?limit=5";
        saved.Body.Mode = BodyMode.Json;
        saved.Body.Text = "{}";
        saved.IsDirty = false;
        await _client.DisposeAsync();

        await using var reopened = NewClient();
        await reopened.InitializeAsync();

        var tab = Assert.Single(reopened.Tabs);
        Assert.Equal(
            (false, "https://api.example.com/pets?limit=5", "{}"),
            (tab.IsDirty, tab.Address.Text, tab.Body.Text));

        tab.Address.Query.Rows[0].Value = "9";
        Assert.Equal((true, "https://api.example.com/pets?limit=9"), (tab.IsDirty, tab.Address.Text));
    }

    [Fact]
    public async Task ClosedTabEditedAfterwardsNoLongerListens()
    {
        var tab = NewSavedRequest();
        await _client.CloseTabCommand.ExecuteAsync(tab);
        Assert.Empty(_client.Tabs);

        tab.Settings.TimeoutSeconds = 5;

        Assert.False(tab.IsDirty);
    }

    [Fact]
    public async Task CollectionSettingsProxyChosenDescribesAndSavesIt()
    {
        var collection = new ApiCollection { Name = "Pets" };
        var dialog = new CollectionSettingsViewModel(new WeakReferenceMessenger(), collection, ProxyConfiguration.Direct);
        Assert.Contains("Settings", dialog.Proxy.Effective, StringComparison.Ordinal);

        dialog.Proxy.Mode = ProxyOverrideMode.Custom;
        dialog.Proxy.Address = "proxy.example.com:8080";
        Assert.Contains("proxy.example.com:8080", dialog.Proxy.Effective, StringComparison.Ordinal);

        dialog.SaveCommand.Execute(null);
        Assert.True(await dialog.Completion);
        Assert.Equal((ProxyOverrideMode.Custom, "proxy.example.com:8080"), (collection.Proxy.Mode, collection.Proxy.Address));
    }

    [Fact]
    public void BodyModeGrpcShowsTheMessageAndReplacesTheMethod()
    {
        var tab = NewRequest();
        tab.Section = ApiSections.Params;

        tab.Body.Mode = BodyMode.Grpc;

        Assert.Equal((ApiRequestTabViewModel.GrpcMethodLabel, ApiSections.Body), (tab.Method, tab.Section));
    }

    [Fact]
    public void BodyModeGraphQLAfterGrpcIsAPostWithoutANote()
    {
        var tab = NewRequest();
        tab.Body.Mode = BodyMode.Grpc;
        var status = _client.Status;

        tab.Body.Mode = BodyMode.GraphQL;

        Assert.Equal(("POST", status), (tab.Method, _client.Status));
    }

    [Fact]
    public void BodyModeGraphQLOnAGetBecomesAPostAndSaysSo()
    {
        var tab = NewRequest();

        tab.Body.Mode = BodyMode.GraphQL;

        Assert.Equal("POST", tab.Method);
        Assert.StartsWith("GraphQL is sent as a POST.", _client.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void BodyModeJsonOnAGetKeepsTheMethod()
    {
        var tab = NewRequest();

        tab.Body.Mode = BodyMode.Json;

        Assert.Equal("GET", tab.Method);
    }

    private ApiClientViewModel NewClient() =>
        new(new ApiStore(_root, PlainSecretProtector.Instance), _proxy, _dialogs, _dialogs, _desktop, _desktop);

    private ApiRequestTabViewModel NewRequest()
    {
        _client.NewRequestCommand.Execute(null);

        return _client.SelectedTab ?? throw new InvalidOperationException("A new request did not open a tab.");
    }

    private ApiRequestTabViewModel NewSavedRequest()
    {
        var tab = NewRequest();
        tab.IsDirty = false;

        return tab;
    }

    // The story is longer than a test compares whole.
    private static JsonTreeNode NodeAt(string path)
    {
        var story = new string('a', 100_000);
        var json = $$"""{ "name": "Rex", "age": 3, "tags": ["good"], "owner": { "id": 1 }, "story": "{{story}}" }""";
        var root = JsonTree.Build(json, out var error) ?? throw new InvalidOperationException(error);

        return WithDescendants(root).Single(node => node.Path == path);
    }

    private static IEnumerable<JsonTreeNode> WithDescendants(JsonTreeNode node) =>
        node.Children.SelectMany(WithDescendants).Prepend(node);
}
