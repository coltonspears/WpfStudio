using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AvalonDock;
using AvalonDock.Layout;
using ICSharpCode.AvalonEdit;
using WpfStudio.Api.Models;
using WpfStudio.Api.Testing;
using WpfStudio.App.Controls;
using WpfStudio.App.Features.Api;
using WpfStudio.App.Features.ApiContract;

namespace WpfStudio.App.Tests;

/// <summary>
/// The user guide's recorded scenes, by name. Each starts from the shell as the previous scene left it, and first sets up
/// off camera whatever an earlier scene would have done, so any one can be recorded on its own.
/// </summary>
public sealed partial class ShellSmokeTests
{
    /// <summary>Every scene, in the order "all" records them: what is new, the Workspace chapter's, this file's API client scenes, then each other chapter's file.</summary>
    private static readonly Dictionary<string, Func<GuideStage, GuideRecorder, Task>> GuideScenes =
        new(WhatsNewGuideScenes().Concat(WorkspaceGuideScenes()).Concat(FileGuideScenes()).Concat(ApiGuideScenes()).Concat(XamlGuideScenes()).Concat(AgentGuideScenes()).Concat(AgentToolsGuideScenes()).Concat(DebuggingGuideScenes()).Concat(ProfilingGuideScenes()).Concat(BenchmarkGuideScenes()));

    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> ApiGuideScenes() => new()
    {
        ["probe"] = RecordProbeAsync,
        ["openapi"] = RecordOpenApiAsync,
        ["mock"] = RecordMockAsync,
        ["http"] = RecordSendAsync,
        ["auth"] = RecordAuthAsync,
        ["checks"] = RecordChecksAsync,
        ["history"] = RecordHistoryAsync,
        ["runner"] = RecordRunnerAsync,
        ["data"] = RecordDataAsync,
        ["contract"] = RecordContractAsync,
        ["models"] = RecordModelsAsync,
    };

    /// <summary>The address in the practice contract's servers list, so its requests reach the mock without changes.</summary>
    private const int GuideMockPort = 48623;
    private const string GuideApi = "Order desk";

    /// <summary>Checks the recorder itself: a new request, typing, and a drop-down list drawn over the window.</summary>
    private static async Task RecordProbeAsync(GuideStage stage, GuideRecorder recorder)
    {
        recorder.Beat("Open Tools › API client and start a new request.", "Open the API client and start a new request.");
        await stage.Shell.OpenApiClientCommand.ExecuteAsync(null);
        await recorder.Until(() => recorder.FindAll<ApiClientPane>().Any(), "the API client");
        await recorder.Hold();
        await recorder.Click(recorder.Find<Button>(button => button.Content as string == "New request" || button.ToolTip as string == "New request"));
        recorder.Beat("Type the address.", "Type the address of the request.");
        var address = recorder.Named<TextBox>("Request URL");
        recorder.Focus(address, 120);
        await recorder.Type(address, "http://127.0.0.1:48623/orders?region=North");
        recorder.Beat("Choose the method.", "Then choose its method.");
        var method = recorder.Named<ComboBox>("HTTP method");
        await recorder.PointAt(method);
        method.IsDropDownOpen = true;
        await recorder.Hold(1.5);
        method.IsDropDownOpen = false;
        await recorder.Hold();
    }

    private static async Task RecordOpenApiAsync(GuideStage stage, GuideRecorder recorder)
    {
        var api = await GuideApiClientAsync(stage, recorder);
        recorder.Beat("Build a collection from OpenAPI",
            "Build a collection from OpenAPI. The practice files include orders.json: a small order service with eleven operations, an example for each, and two ways to sign in.");
        await recorder.Hold(2.5);

        recorder.Beat("Choose Import a file, and pick orders.json from the practice files.", "Choose Import a file, and pick orders.json from the practice files.");
        stage.Dialogs.Files.Enqueue(Path.Combine(stage.Practice, "orders.json"));
        await recorder.Click(recorder.Named<Button>("Import a file…"));
        await recorder.Until(() => api.Tree.Any(node => node.Name == GuideApi), "the import");
        recorder.Focus(60, recorder.Named<TreeView>("Collections"));
        await recorder.Hold(1.5);

        recorder.Beat("Each tag becomes a folder: Orders, Customers, Products, Reports and Sign-in.",
            "Each tag in the contract becomes a folder. Orders holds five operations: list, create, get, change and cancel.");
        var tree = recorder.Named<TreeView>("Collections");
        recorder.Focus(60, tree);
        await recorder.Click(GuideExpander(recorder, "Orders"));
        await recorder.Hold(1.5);

        recorder.Beat("Open Get an order: {{baseUrl}} comes from the contract, and {id} is a path parameter.",
            "Open Get an order. The address starts with baseUrl, a collection variable set from the contract's server, and id is a path parameter, already filled with the example: 104.");
        await GuideOpenAsync(recorder, api, "Get an order");
        var address = recorder.Named<TextBox>("Request URL");
        recorder.Focus(30, tree, address);
        await recorder.Hold(1.2);
        var path = recorder.Find<TextBlock>(text => text.Text == "PATH PARAMETERS");
        recorder.Focus(40, address, path);
        await recorder.PointAt(GuideRowValue(recorder, "id"), 1.6);

        recorder.Beat("Open Create an order: its body is the contract's example, ready to send.",
            "Open Create an order. Its body is the contract's example: a customer and two order lines, ready to send.");
        await GuideOpenAsync(recorder, api, "Create an order");
        await recorder.Click(GuideSection(recorder, "Body"));
        recorder.Focus(30, address, recorder.Named<FrameworkElement>("Request body"));
        await recorder.Hold(2.5);
    }

    private static async Task RecordMockAsync(GuideStage stage, GuideRecorder recorder)
    {
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        var mock = api.MockServer;
        recorder.Beat("Run a local mock server",
            "Run a local mock server. It answers every operation in the contract from its examples, on this computer only, so you can try the API before its back end exists.");
        await recorder.Hold(2.5);

        recorder.Beat("Choose Mock server, pick Order desk, then Mock from OpenAPI.", "Choose Mock server, pick Order desk, then Mock from OpenAPI.");
        await recorder.Click(recorder.Find<Button>(button => button.Command == mock.OpenCommand));
        await recorder.Until(() => recorder.FindAll<MockServerView>().Any(), "the mock server");
        var view = recorder.Find<MockServerView>();
        await recorder.Choose(GuideRecorder.Named<ComboBox>(view, "Collection to mock"), GuideApi);
        await recorder.Click(GuideRecorder.Named<Button>(view, "Mock from OpenAPI"));
        await recorder.Until(() => mock.Routes.Items.Count >= 11, "the routes");
        recorder.Focus(30, GuideRecorder.Named<DataGrid>(view, "Mock routes"));
        await recorder.Hold(1.5);

        recorder.Beat("Each operation is a route. Its first success answers; the errors wait for x-mock-response.",
            "Each operation is now a route. Select Get an order: it answers with its 200, and keeps the 401 and the 404 for requests that ask for them with the x-mock-response header.");
        var row = recorder.Find<DataGridRow>(row => row.Item is MockRouteViewModel { Method: "GET", Path: "/orders/{id}" });
        await recorder.Click(row, () => mock.Routes.Selected = (MockRouteViewModel)row.Item);
        recorder.Focus(30, GuideRecorder.Named<ListBox>(view, "Responses"), GuideRecorder.Named<FrameworkElement>(view, "Response body"));
        await recorder.Hold(2.5);

        recorder.Beat($"Clear Free port, set the port to {GuideMockPort} from the contract's address, and choose Start.",
            "Clear Free port, and set the port to 48623, the one in the contract's address. Then choose Start.");
        var freePort = GuideRecorder.Named<CheckBox>(view, "Free port");
        recorder.Focus(30, freePort, GuideRecorder.Named<Button>(view, "Start"));
        await recorder.Click(freePort);
        var port = GuideRecorder.Named<NumberBox>(view, "Port");
        await recorder.Type(port, GuideMockPort.ToString(System.Globalization.CultureInfo.InvariantCulture), perFrame: 1);
        port.Commit();
        await recorder.Click(GuideRecorder.Named<Button>(view, "Start"));
        await recorder.Until(() => mock.IsRunning, "the mock server to start");
        recorder.Focus(30, GuideRecorder.Named<Button>(view, "Stop"), GuideRecorder.Named<FrameworkElement>(view, "Mock server address"));
        await recorder.Hold(2);

        recorder.Beat("Close the panel. The server keeps running, and the toolbar shows its port.",
            "Close the panel. The server keeps running, and the toolbar button shows its port until you stop it.");
        await recorder.Click(Descendants<Button>(view).First(button => button.Command == mock.CloseCommand));
        await recorder.Until(() => !mock.IsOpen, "the mock server to close");
        recorder.Focus(40, recorder.Find<Button>(button => button.Command == mock.OpenCommand));
        await recorder.Hold(2);
    }

    private static async Task RecordSendAsync(GuideStage stage, GuideRecorder recorder)
    {
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        await GuideMockAsync(api);
        recorder.Beat("Send requests",
            "Send requests. With the mock running, every operation in Order desk has a server to answer it. The mock doesn't check credentials, so sign-in can wait for the next topic.");
        await recorder.Hold(2.5);

        recorder.Beat("Open Check the service and choose Send. It needs no sign-in.",
            "Open Check the service, and choose Send. It is the one operation that needs no sign-in.");
        await GuideOpenAsync(recorder, api, "Check the service");
        await GuideSendAsync(recorder, api);
        await recorder.Hold(2);

        recorder.Beat("Open List orders, and tick region: the address follows the table.",
            "Open List orders. Its query parameters come from the contract, switched off. Tick region, and the address follows.");
        await GuideOpenAsync(recorder, api, "List orders", folder: "Orders");
        var address = recorder.Named<TextBox>("Request URL");
        var query = recorder.Find<TextBlock>(text => text.Text == "QUERY PARAMETERS");
        recorder.Focus(30, address, query, GuideRowValue(recorder, "limit"));
        await recorder.Click(GuideRowEnabled(recorder, "region"));
        await recorder.Hold(1.5);

        recorder.Beat("Send it. The response lists the North region's orders.", "Send it. The mock answers with the contract's example: three orders from the North region.");
        await GuideSendAsync(recorder, api);
        await recorder.Hold(2.5);

        recorder.Beat("Open Get an order and send it, for one order with its lines.",
            "Open Get an order, and send it. Its path parameter is already 104, so you get that order with its lines.");
        await GuideOpenAsync(recorder, api, "Get an order", folder: "Orders");
        await GuideSendAsync(recorder, api);
        await recorder.Hold(2.5);

        recorder.Beat("Open Create an order and send its body: the mock answers 201 Created.",
            "Open Create an order, and send its example body. The mock answers 201 Created, with the new order.");
        await GuideOpenAsync(recorder, api, "Create an order", folder: "Orders");
        await recorder.Click(GuideSection(recorder, "Body"));
        await GuideSendAsync(recorder, api);
        await recorder.Hold(2.5);

        recorder.Beat("History keeps every request sent, to open again or compare.", "History keeps every request you send, to open again or to compare.");
        await recorder.Click(recorder.Find<RadioButton>(button => button.Content as string == "History" && button.GroupName.Length == 0 && GuideInSidebar(button)));
        recorder.Focus(30, recorder.Named<ListBox>("Sent requests"));
        await recorder.Hold(2.5);
        api.SidebarView = "Collections";
    }

    private static async Task RecordAuthAsync(GuideStage stage, GuideRecorder recorder)
    {
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        await GuideMockAsync(api);
        recorder.Beat("Sign in with tokens and API keys",
            "Sign in to an API. Order desk wants a bearer token on most operations, and an API key on its reports. The import read both from the contract.");
        await recorder.Hold(2.5);

        recorder.Beat("Right-click Order desk and choose Collection settings. Its secrets are variables.",
            "Right-click Order desk, and choose Collection settings. The bearer token and the API key are variables of their own, marked secret.");
        var collection = GuideTreeItem(recorder, GuideApi);
        await recorder.RightClick(GuideHeader(collection), collection);
        await recorder.Click(recorder.Find<MenuItem>(item => item.Header as string == "Collection settings…"));
        await recorder.Until(() => api.CollectionSettings is not null, "the collection settings");
        var settings = recorder.Find<FrameworkElement>(element => element.DataContext == api.CollectionSettings && element is Border);
        recorder.Focus(20, settings);
        await recorder.Hold(1.5);

        recorder.Beat("Type the practice API key into apiKey. Secrets are hidden on screen and protected on disk.",
            "Type the practice key into apiKey. A secret is hidden on screen, protected for your Windows account on disk, and left out when you export.");
        await recorder.Type(GuideRowValue(recorder, "apiKey"), "od-reports-7731");
        await recorder.Hold(0.6);

        recorder.Beat("Under Auth, choose OAuth 2.0 and Client credentials, so the token is fetched for you.",
            "Under Auth, the collection sends the bearer token variable. Switch it to OAuth 2.0, with the client credentials grant, and WpfStudio fetches the token for you.");
        await recorder.Click(GuideRecorder.Named<RadioButton>(settings, "Auth"));
        await recorder.Hold(1);
        await recorder.Choose(GuideRecorder.Named<ComboBox>(settings, "Authorization type"), "OAuth 2.0");
        await recorder.Choose(GuideRecorder.Named<ComboBox>(settings, "OAuth grant"), "Client credentials");

        recorder.Beat("Point Token URL at the mock's /oauth/token, and enter a client ID, secret and scopes.",
            "Point the token URL at the mock's /oauth/token, and enter a client ID, a secret and the scopes. The mock accepts any.");
        await recorder.Type(GuideRecorder.Named<TextBox>(settings, "Token URL"), "{{baseUrl}}/oauth/token");
        await recorder.Type(GuideRecorder.Named<TextBox>(settings, "Client ID"), "desk-app");
        await recorder.Type(GuideRecorder.Named<PasswordBox>(settings, "Client secret"), "practice-secret");
        await recorder.Type(GuideRecorder.Named<TextBox>(settings, "Scopes"), "orders:read orders:write");

        recorder.Beat("Choose Get new token. The mock's token lasts an hour; sending renews it. Then Save.",
            "Choose Get new token. The mock hands back a token that lasts an hour, and sending renews it when it runs out. Then save.");
        var auth = api.CollectionSettings?.Auth.OAuth ?? throw new InvalidOperationException("The collection's settings are not open.");
        await recorder.Click(GuideRecorder.Named<Button>(settings, "Get new token"));
        await recorder.Until(() => auth.TokenStatus.StartsWith("Expires", StringComparison.Ordinal), "the token");
        await recorder.Hold(2);
        await recorder.Click(Descendants<Button>(settings).First(button => button.IsVisible && button.Content as string == "Save"));
        await recorder.Until(() => api.CollectionSettings is null, "the settings to close");

        recorder.Beat("Send List orders: every request that inherits the collection's sign-in carries the token.",
            "Send List orders. Every request set to inherit the collection's sign-in now carries the token.");
        await GuideOpenAsync(recorder, api, "List orders", folder: "Orders");
        await recorder.Click(GuideSection(recorder, "Auth"));
        await recorder.Hold(1);
        await GuideSendAsync(recorder, api);
        await recorder.Hold(1.5);

        recorder.Beat("The mock's log shows what arrived: the token request, then the bearer token.",
            "The mock's log shows what arrived. First the token request, then List orders, with the bearer token in its Authorization header.");
        await GuideShowLoggedAsync(recorder, api, "/orders");

        recorder.Beat("Daily sales signs in its own way: the API key, sent in the X-API-Key header.",
            "Daily sales signs in its own way. The contract gives the reports an API key, sent in the X-API-Key header, from the variable you filled in.");
        await GuideOpenAsync(recorder, api, "Daily sales", folder: "Reports");
        await recorder.Click(GuideSection(recorder, "Auth"));
        recorder.Focus(30, recorder.Named<TextBox>("Request URL"), recorder.Named<ComboBox>("Authorization type"), recorder.Named<ComboBox>("API key location"));
        await recorder.Hold(2);
        await GuideSendAsync(recorder, api);
        await recorder.Hold(1.5);

        recorder.Beat("The key arrives in its header, and the report comes back.", "In the mock's log, the key arrived in its header, and the report came back.");
        await GuideShowLoggedAsync(recorder, api, "/reports/daily-sales");
    }

    private static async Task RecordChecksAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        await GuideMockAsync(api);
        recorder.Beat("Test a response and capture a value",
            "Test a response and capture a value. Tests check each response as it arrives, and a capture keeps a value from it for the requests that follow.");
        await recorder.Hold(2.5);

        recorder.Beat("Open List orders and its Tests section. Choose Add test: it expects status 200.",
            "Open List orders, and its Tests section. Choose Add test, and the new test expects the status to be 200.");
        await GuideOpenAsync(recorder, api, "List orders", folder: "Orders");
        var tab = api.SelectedTab!;
        await recorder.Click(GuideSection(recorder, "Tests"));
        var addTest = recorder.Named<Button>("Add test");
        var testsLabel = recorder.Find<TextBlock>(text => text.Text == "TESTS");
        recorder.Focus(30, testsLabel, addTest);
        await recorder.Click(addTest);
        recorder.Focus(30, testsLabel, addTest, GuideCheckRows<ResponseTestRowViewModel>(recorder).Last());
        await recorder.Hold(1.5);

        recorder.Beat("Send it, open Tree in the response, and expand the first order.",
            "Send it, and open the response's Tree view. Expand the first order to see its values.");
        await GuideSendAsync(recorder, api);
        await recorder.Click(GuideResponseSection(recorder, "Tree"));
        var caption = recorder.Find<TextBlock>(text => text.Text.StartsWith("Right-click a value", StringComparison.Ordinal));
        recorder.Focus(40, caption, GuideJsonItem(recorder, "$"));
        await GuideExpandJsonAsync(recorder, "$");
        await GuideExpandJsonAsync(recorder, "$[0]");
        recorder.Focus(40, caption, GuideJsonItem(recorder, "$[0]"));
        await recorder.Hold(1.5);

        recorder.Beat("Right-click region and choose Add test for this value: it expects North.",
            "Right-click its region, and choose Add test for this value. The new test expects North at that path.");
        var region = GuideJsonItem(recorder, "$[0].region");
        await recorder.RightClick(GuideHeader(region), region);
        recorder.Focus(30, GuideHeader(region), region.ContextMenu!);
        await recorder.Hold(0.6);
        var addValueTest = recorder.Find<MenuItem>(item => item.Header as string == "Add test for this value");
        await recorder.Click(addValueTest, () => GuideInvoke(addValueTest));
        await recorder.Until(() => tab.Checks.Tests.Any(test => test.Target == "$[0].region"), "the test for region");
        recorder.Focus(30, testsLabel, addTest, GuideCheckRows<ResponseTestRowViewModel>(recorder).Last());
        await recorder.Hold(2);

        recorder.Beat("Send again: both tests pass, and the count shows beside the status.",
            "Send it again. Both tests pass, and the count beside the status says so. The response's Tests tab lists each one.");
        await GuideSendAsync(recorder, api);
        recorder.Focus(GuideResponseStatus(recorder), 30);
        await recorder.Hold(1.2);
        await recorder.Click(GuideResponseSection(recorder, "Tests"));
        GuideFocus(recorder, 30, GuideArea(stage, GuideResponseStatus(recorder)), GuideArea(stage, GuideResponseChecks(recorder, tab), 600));
        await recorder.Hold(2.5);

        recorder.Beat("Choose Add capture. Name it orderId, and take it from $[0].id, the first order's id.",
            "Choose Add capture. Name the variable orderId, and take it from the first order's id.");
        var addCapture = recorder.Named<Button>("Add capture");
        var capturesLabel = recorder.Find<TextBlock>(text => text.Text == "CAPTURES");
        recorder.Focus(30, capturesLabel, addCapture);
        await recorder.Click(addCapture);
        var capture = tab.Checks.Captures[^1];
        var row = recorder.Find<Grid>(grid => grid.Name == "Row" && grid.DataContext == capture);
        recorder.Focus(30, capturesLabel, addCapture, row);
        await recorder.Type(GuideRecorder.Named<TextBox>(row, "Variable"), "orderId");
        await GuideTypeAsync(recorder, GuideRecorder.Named<ComboBox>(row, "JSON path, header or regular expression"), "$[0].id");
        await recorder.Until(() => capture.Expression == "$[0].id", "the capture's path");
        await recorder.Hold(1.2);

        recorder.Beat("Send and save. The capture stores 104 in orderId, a variable of the collection.",
            "Send it, and save the request. The capture stores 104 in orderId. With no environment chosen, it goes to the collection's variables.");
        await GuideSendAsync(recorder, api);
        GuideFocus(recorder, 30, GuideArea(stage, GuideResponseStatus(recorder)), GuideArea(stage, GuideResponseChecks(recorder, tab), 600));
        await recorder.Hold(2.5);
        var save = GuideSaveButton(recorder);
        recorder.Focus(60, save);
        await recorder.Click(save);
        await recorder.Until(() => !tab.IsDirty, "the save");
        await recorder.Hold(0.8);

        recorder.Beat("Open Get an order, type {{orderId}} as its id, and save it.",
            "Open Get an order, and type orderId in double braces as its id, in place of the example. Then save it.");
        await GuideOpenAsync(recorder, api, "Get an order", folder: "Orders");
        var get = api.SelectedTab!;
        await recorder.Click(GuideSection(recorder, "Params"));
        var id = GuideRowValue(recorder, "id");
        recorder.Focus(30, recorder.Named<TextBox>("Request URL"), recorder.Find<TextBlock>(text => text.Text == "PATH PARAMETERS"), id);
        await recorder.Type(id, "{{orderId}}");
        await recorder.Hold(0.8);
        await recorder.Click(GuideSaveButton(recorder));
        await recorder.Until(() => !get.IsDirty, "the save");
        await recorder.Hold(0.8);

        recorder.Beat("Send it. The response details show the address it used: /orders/104.",
            "Send it. The response's details show the address it went to, with 104 filled in from the variable.");
        await GuideSendAsync(recorder, api);
        await recorder.Click(GuideResponseSection(recorder, "Details"));
        var details = recorder.Find<TextBox>(box => box.Text.Contains("/orders/104", StringComparison.Ordinal));
        GuideFocus(recorder, 30, GuideArea(stage, GuideResponseStatus(recorder)), GuideArea(stage, details, GuideTextWidth(details)));
        await recorder.Hold(3);
    }

    private static async Task RecordHistoryAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        await GuideMockAsync(api);
        GuideResetTab(api, "Get an order");
        recorder.Beat("Compare saved responses",
            "Compare saved responses. A saved request keeps the responses it gets, so you can see what changed from one send to the next.");
        await recorder.Hold(2.5);

        recorder.Beat("Open Get an order and send it: the mock answers 200, with order 104.",
            "Open Get an order, and send it. The mock answers 200, with order 104 and its lines.");
        await GuideOpenAsync(recorder, api, "Get an order", folder: "Orders");
        var tab = api.SelectedTab!;
        await GuideSendAsync(recorder, api);
        GuideFocus(recorder, 30, GuideArea(stage, GuideResponseStatus(recorder)), GuideArea(stage, recorder.Named<FrameworkElement>("Response body"), 640));
        await recorder.Hold(2);

        recorder.Beat("Under Headers, add x-mock-response with the value 404, and send again.",
            "Under Headers, add x-mock-response with the value 404, and send it again. This time the mock answers 404 Not Found.");
        await recorder.Click(GuideSection(recorder, "Headers"));
        var name = recorder.Find<ComboBox>(box => box.DataContext is KeyValueRowViewModel { IsBlank: true } && AutomationProperties.GetName(box) == "Header name");
        var header = (FrameworkElement)VisualTreeHelper.GetParent(name);
        recorder.Focus(40, recorder.Find<TextBlock>(text => text.Text == "HEADERS"), header);
        await GuideTypeAsync(recorder, name, "x-mock-response", perFrame: 3);
        await GuideTypeAsync(recorder, GuideRecorder.Named<ComboBox>(header, "Header value"), "404");
        await recorder.Hold(0.8);
        await GuideSendAsync(recorder, api);
        GuideFocus(recorder, 30, GuideArea(stage, GuideResponseStatus(recorder)), GuideArea(stage, recorder.Named<FrameworkElement>("Response body"), 640));
        await recorder.Hold(2);

        recorder.Beat("Open History in the response: each response is kept, newest first.",
            "Open History in the response. Each response is kept there, newest first, with its status, time and size.");
        var history = tab.History;
        await recorder.Click(GuideResponseSection(recorder, "History"));
        var kept = recorder.Named<ListBox>("Kept responses");
        recorder.Focus(30, GuideResponseStatus(recorder), kept);
        await recorder.Hold(2);

        recorder.Beat("Choose the 404, then pick the 200 under Compare with.", "Choose the 404, then pick the 200 under Compare with.");
        var newest = history.Entries.First(entry => entry.Record.StatusCode == 404);
        var item = GuideContainer(kept, newest);
        recorder.Focus(30, GuideResponseStatus(recorder), kept);
        await recorder.Click(item, () => ((ListBoxItem)item).IsSelected = true);
        await recorder.Until(() => history.Selected == newest, "the kept response");
        var compare = recorder.Named<ComboBox>("Compare with");
        recorder.Focus(30, item, compare);
        await recorder.Hold(0.8);
        await GuideChooseAsync(recorder, compare, history.CompareChoices.First(entry => entry.Record.StatusCode == 200).Label);
        await recorder.Until(() => history.IsComparing && history.DiffSummary.Length > 0, "the comparison");
        await recorder.Hold(1);

        recorder.Beat("The comparison lists what changed: here the status and the body, line by line.",
            "The comparison lists what changed, here the status and the body, and the diff shows their lines side by side.");
        var summary = recorder.Find<TextBlock>(text => text.Text == history.DiffSummary);
        recorder.Focus(20, summary, recorder.Named<FrameworkElement>("Response diff"));
        await recorder.Hold(3.5);

        recorder.Beat("Point at a kept response to see the request it answered: method and address.",
            "Point at a kept response to see the request it answered, with its method and full address.");
        recorder.Focus(60, item);
        await GuideToolTipAsync(recorder, item, newest.ToolTip, 3);

        // Off camera: the header goes, so later scenes get the 200 again.
        tab.Headers.RemoveCommand.Execute(tab.Headers.Rows.First(row => row.Key == "x-mock-response"));
        tab.IsDirty = false;
        GuideResetTab(api, "Get an order");
        await Idle();
    }

    private static async Task RecordRunnerAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        await GuideMockAsync(api);
        await GuideChecksAsync(api);
        recorder.Beat("Run a request collection",
            "Run a request collection. The runner sends every request of a folder or a collection in order, with their tests, and lists how each one went.");
        await recorder.Hold(2.5);

        recorder.Beat("Right-click the Orders folder and choose Run.",
            "Right-click the Orders folder, and choose Run. Its five requests run in the order the sidebar shows them.");
        var runner = await GuideRunnerAsync(recorder, api, "Orders");
        var view = recorder.Find<ApiRunnerView>();
        var card = (FrameworkElement)VisualTreeHelper.GetChild((DependencyObject)view.Content, 0);
        recorder.Focus(card, 10);
        await recorder.Hold(1.5);

        recorder.Beat("Set Iterations to 2 and the delay to 200 ms, and tick Stop at the first failure.",
            "Set the iterations to 2 and the delay to 200 milliseconds, and tick Stop at the first failure.");
        var iterations = GuideRecorder.Named<NumberBox>(view, "Iterations");
        var delay = GuideRecorder.Named<NumberBox>(view, "Delay between requests in milliseconds");
        var stop = GuideRecorder.Named<CheckBox>(view, "Stop at the first failure");
        var run = GuideRecorder.Named<Button>(view, "Run");
        recorder.Focus(30, iterations, stop, run);
        await recorder.Type(iterations, "2", perFrame: 1);
        iterations.Commit();
        await recorder.Type(delay, "200", perFrame: 1);
        delay.Commit();
        await recorder.Click(stop);
        await recorder.Hold(1);

        recorder.Beat("Choose Run. Each result appears as its response arrives.",
            "Choose Run. Each result appears as its response arrives, with its status, its time and its tests.");
        var results = GuideRecorder.Named<ListBox>(view, "Run results");
        recorder.Focus(16, iterations, run, results);
        await recorder.Click(run, 0.5);
        await recorder.Until(() => runner.HasReport, "the run");
        await recorder.Hold(1.5);

        recorder.Beat("List orders passes its 2 tests, and Get an order gets 200 with the orderId it captured.",
            "List orders passes both of its tests. Get an order gets 200 OK, because it asks for the orderId that List orders captured.");
        var listResult = runner.Results.First(result => result.Result.Name == "List orders");
        var list = GuideContainer(results, listResult);
        var getResult = runner.Results.First(result => result.Result.Name == "Get an order");
        var get = GuideContainer(results, getResult);
        recorder.Focus(30, list, get);
        await recorder.Hold(1);
        await recorder.PointAt(Descendants<TextBlock>(list).First(text => text.Text == listResult.TestsText), 1.5);
        await recorder.PointAt(Descendants<TextBlock>(get).First(text => text.Text == getResult.StatusText), 2);

        recorder.Beat("The summary counts what passed. Save it as JSON, or JUnit XML for a build server.",
            "The summary counts the requests and tests that passed. Save the results as JSON, or as JUnit XML for a build server.");
        var json = GuideRecorder.Named<Button>(view, "Save as JSON…");
        var junit = GuideRecorder.Named<Button>(view, "Save as JUnit XML…");
        recorder.Focus(24, Descendants<TextBlock>(view).First(text => text.Text == runner.Summary), GuideRecorder.Named<Button>(view, "Save as CSV…"));
        await recorder.Hold(2);
        await recorder.PointAt(json, 0.8);
        await recorder.PointAt(junit, 1.5);

        // Off camera.
        runner.CloseCommand.Execute(null);
        await Idle();
    }

    private static async Task RecordDataAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        await GuideMockAsync(api);
        await GuideChecksAsync(api);
        recorder.Beat("Repeat a run for rows of data",
            "Repeat a run for rows of data. Each row of a CSV or JSON file is one pass of the run, and its columns are variables for that pass.");
        await recorder.Hold(2.5);

        recorder.Beat("In List orders, set region to {{region}} and save, so each row can fill it in.",
            "In List orders, set the region parameter to region in double braces, and save. Each row of the file fills it in.");
        await GuideOpenAsync(recorder, api, "List orders", folder: "Orders");
        var tab = api.SelectedTab!;
        await recorder.Click(GuideSection(recorder, "Params"));
        recorder.Focus(30, recorder.Named<TextBox>("Request URL"), recorder.Find<TextBlock>(text => text.Text == "QUERY PARAMETERS"), GuideRowValue(recorder, "limit"));
        if (!tab.Address.Query.Rows.First(row => row.Key == "region").IsEnabled)
        {
            await recorder.Click(GuideRowEnabled(recorder, "region"));
        }

        await recorder.Type(GuideRowValue(recorder, "region"), "{{region}}");
        await recorder.Hold(0.8);
        await recorder.Click(GuideSaveButton(recorder));
        await recorder.Until(() => !tab.IsDirty, "the save");
        await recorder.Hold(0.8);

        recorder.Beat("Right-click Orders, choose Run, and Browse on the Data row for regions.csv.",
            "Right-click Orders, and choose Run. On the Data row, choose Browse, and pick regions.csv from the practice files.");
        var runner = await GuideRunnerAsync(recorder, api, "Orders");
        var view = recorder.Find<ApiRunnerView>();
        var browse = GuideRecorder.Named<Button>(view, "Browse…");
        recorder.Focus(30, GuideRecorder.Named<TextBox>(view, "Data file"), browse);
        stage.Dialogs.Files.Enqueue(Path.Combine(stage.Practice, "regions.csv"));
        await recorder.Click(browse);
        await recorder.Until(() => runner.Data.HasFile && !runner.Data.IsLoading, "the data file");
        await recorder.Hold(0.8);

        recorder.Beat("The preview shows both rows. region is used, and expectedStatus checks each status.",
            "The preview shows its two rows, North and West. List orders uses the region column, and expectedStatus checks the status it gets.");
        var preview = recorder.Find<ContentControl>(control => ReferenceEquals(control.Content, runner.Data));
        recorder.Focus(24, GuideRecorder.Named<TextBox>(view, "Data file"), preview);
        await recorder.Hold(3.5);

        recorder.Beat("Choose Run. Each row is one pass of the folder, under a header of its own.",
            "Choose Run. Each row is one pass of the folder, listed under a header with the row's values.");
        var run = GuideRecorder.Named<Button>(view, "Run");
        var results = GuideRecorder.Named<ListBox>(view, "Run results");
        recorder.Focus(16, run, results);
        await recorder.Click(run, 0.5);
        await recorder.Until(() => runner.HasReport, "the run");
        await recorder.Hold(1.5);

        recorder.Beat("Both rows pass: List orders asked for North, then West, and got the expected 200.",
            "Both rows pass. List orders was sent once for North and once for West, and got the expected 200 each time.");
        var north = GuideContainer(results, runner.Results.First(result => result.Result.Name == "List orders"));
        var west = runner.Results.Last(result => result.Result.Name == "List orders");
        var westItem = GuideContainer(results, west);
        var rows = Descendants<TextBlock>(results).Where(text => text.Text.StartsWith("Row ", StringComparison.Ordinal)).ToArray();
        recorder.Focus(20, [.. rows, north, westItem]);
        await recorder.Hold(1.5);
        await recorder.PointAt(rows[0], 1);
        await recorder.PointAt(rows[^1], 1);
        await recorder.PointAt(Descendants<TextBlock>(westItem).First(text => text.Text == west.StatusText), 1.5);

        // Off camera: the runner forgets the file, and List orders asks for North again.
        await runner.Data.ClearCommand.ExecuteAsync(null);
        runner.CloseCommand.Execute(null);
        tab.Address.Query.Rows.First(row => row.Key == "region").Value = "North";
        await api.SaveTabAsync(tab, saveAs: false);
        GuideResetTab(api, "List orders");
        await Idle();
    }

    private static async Task RecordContractAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        await GuideMockAsync(api);
        recorder.Beat("Check responses against a contract",
            "Check responses against a contract. The check holds each request's latest response against what the OpenAPI document says it should be.");
        await recorder.Hold(2.5);

        recorder.Beat("Choose Tools › Check API against OpenAPI.", "Choose Tools, then Check API against OpenAPI.");
        var contract = await GuideContractAsync(stage, recorder);
        var overlay = recorder.Named<FrameworkElement>("Check API against OpenAPI");
        var check = GuideRecorder.Named<Button>(overlay, "Check");
        recorder.Focus(24, Descendants<TextBlock>(overlay).First(text => text.Text == "Check API against OpenAPI"), check);
        await recorder.Hold(1.2);

        recorder.Beat("Pick Order desk, orders.json, and Latest responses from history, which sends nothing.",
            "Pick the Order desk collection, the orders.json it was imported from, and the latest responses from history. That choice sends nothing.");
        var responses = GuideRecorder.Named<ComboBox>(overlay, "Responses");
        recorder.Focus(30, GuideRecorder.Named<ComboBox>(overlay, "Collection"), responses, check);
        await GuideChooseAsync(recorder, GuideRecorder.Named<ComboBox>(overlay, "Collection"), GuideApi);
        await GuideChooseAsync(recorder, GuideRecorder.Named<ComboBox>(overlay, "Description"), "Imported from orders.json");
        await GuideChooseAsync(recorder, responses, "Latest responses from history (sends nothing)");
        await recorder.Hold(1);

        recorder.Beat("Choose Check. A request never sent has no response in its history to check.",
            "Choose Check. A request that was never sent has no response in its history, so there is nothing to check yet.");
        await GuideCheckContractAsync(recorder, contract, check);
        await GuideContractRowAsync(recorder, contract, overlay, "Customers / Get a customer", 3);

        recorder.Beat("Not called is empty: every operation in the contract has a request.",
            "Not called is empty, because every operation in the contract has a request. One without a request would be listed here, as a gap in coverage.");
        recorder.Focus(30, recorder.Find<TextBlock>(text => text.Text == "Not called"), recorder.Find<TextBlock>(text => text.Text.StartsWith("Every documented operation", StringComparison.Ordinal)));
        await recorder.Hold(3);

        recorder.Beat("Close the check, open Get a customer, and send it.", "Close the check, open Get a customer, and send it to the mock.");
        var close = Descendants<Button>(overlay).First(button => button.IsVisible && button.Content as string == "Close");
        recorder.Focus(40, close);
        await recorder.Click(close);
        await recorder.Until(() => !contract.IsOpen, "the check to close");
        recorder.Focus((Rect?)null);
        await GuideOpenAsync(recorder, api, "Get a customer", folder: "Customers");
        await GuideSendAsync(recorder, api);
        GuideFocus(recorder, 30, GuideArea(stage, GuideResponseStatus(recorder)), GuideArea(stage, recorder.Named<FrameworkElement>("Response body"), 640));
        await recorder.Hold(2);

        recorder.Beat("Check again: Get a customer passes, because its response fits the contract.",
            "Open the check again, and choose Check. Get a customer now passes: its response fits the contract.");
        await GuideContractAsync(stage, recorder);
        overlay = recorder.Named<FrameworkElement>("Check API against OpenAPI");
        check = GuideRecorder.Named<Button>(overlay, "Check");
        recorder.Focus(30, GuideRecorder.Named<ComboBox>(overlay, "Collection"), GuideRecorder.Named<ComboBox>(overlay, "Responses"), check);
        await GuideCheckContractAsync(recorder, contract, check);
        await GuideContractRowAsync(recorder, contract, overlay, "Customers / Get a customer", 3.5);

        // Off camera.
        contract.CloseCommand.Execute(null);
        await Idle();
    }

    private static async Task RecordModelsAsync(GuideStage stage, GuideRecorder recorder)
    {
        using var hover = GuideNoHover(stage);
        var api = await GuideApiClientAsync(stage, recorder);
        await GuideImportAsync(stage, api);
        await GuideMockAsync(api);
        GuideResetTab(api, "Get an order");
        recorder.Beat("Generate C# from JSON",
            "Generate C sharp from JSON. A response, or any JSON sample, becomes C sharp classes or records for System.Text.Json or Newtonsoft.Json.");
        await recorder.Hold(2.5);

        recorder.Beat("Open Get an order and send it: one order, with its lines in an array.",
            "Open Get an order, and send it. The response is order 104, with its lines in an array.");
        await GuideOpenAsync(recorder, api, "Get an order", folder: "Orders");
        await GuideSendAsync(recorder, api);
        GuideFocus(recorder, 30, GuideArea(stage, GuideResponseStatus(recorder)), GuideArea(stage, recorder.Named<FrameworkElement>("Response body"), 640));
        await recorder.Hold(2);

        recorder.Beat("Choose Generate C# beside the response. The JSON sample is the response itself.",
            "Choose Generate C sharp beside the response. The source is a JSON sample, filled in with the response.");
        var generator = api.CodeGenerator;
        recorder.Focus(30, GuideResponseBar(recorder));
        await recorder.Click(recorder.Find<Button>(button => button.ToolTip as string == "Generate C# models from this response"));
        await recorder.Until(() => generator.IsOpen && recorder.FindAll<ApiCodeGeneratorView>().Any() && !generator.IsGenerating && generator.Preview.Length > 0, "the code generator");
        var view = recorder.Find<ApiCodeGeneratorView>();
        var name = GuideRecorder.Named<TextBox>(view, "Top-level type name");
        recorder.Focus(20, GuideRecorder.Named<RadioButton>(view, "OpenAPI schemas"), GuideRecorder.Named<FrameworkElement>(view, "JSON sample"), name);
        await recorder.Hold(2.5);

        recorder.Beat("Name the top-level type Order. Each item of lines becomes a class of its own.",
            "Name the top-level type Order. The preview follows, and each item of lines becomes a class of its own: Line.");
        var code = GuideRecorder.Named<TextEditor>(view, "Generated code");
        recorder.Focus(40, name);
        await recorder.Type(name, "Order");
        await recorder.Until(() => !generator.IsGenerating && generator.Preview.Contains("class Line", StringComparison.Ordinal), "the preview");
        recorder.Focus(code, 10);
        await recorder.Hold(1.5);
        GuideScrollTo(code, "class Line");
        await recorder.Hold(2);

        recorder.Beat("Choose the serializer and the C# version your project uses.",
            "Choose the serializer and the C sharp version your project uses. Newtonsoft.Json gets its own attributes.");
        var newtonsoft = GuideRecorder.Named<RadioButton>(view, "Newtonsoft.Json");
        var version = GuideRecorder.Named<ComboBox>(view, "C# version");
        GuideScrollTo(code, "class Order");
        recorder.Focus(30, newtonsoft, version);
        await recorder.Click(newtonsoft);
        await recorder.Until(() => !generator.IsGenerating && generator.Preview.Contains("Newtonsoft", StringComparison.Ordinal), "the Newtonsoft.Json preview");
        recorder.Focus(code, 10);
        await recorder.Hold(1.5);
        recorder.Focus(30, newtonsoft, version);
        await GuideChooseAsync(recorder, version, "C# 10");
        await recorder.Hold(1);

        recorder.Beat("Tick Records instead of classes: Order and Line become records.", "Tick Records instead of classes, and Order and Line become records.");
        var records = await GuideInViewAsync(Descendants<CheckBox>(view).First(box => BindingOperations.GetBinding(box, ToggleButton.IsCheckedProperty)?.Path.Path == nameof(ApiCodeGeneratorViewModel.UseRecords)));
        recorder.Focus(40, records);
        await recorder.Click(records);
        await recorder.Until(() => !generator.IsGenerating && generator.Preview.Contains("record Order", StringComparison.Ordinal), "the records");
        recorder.Focus(code, 10);
        await recorder.Hold(2.5);

        recorder.Beat("Choose OpenAPI schemas and tick Order to use the contract's own types instead.",
            "Choose OpenAPI schemas, and tick Order, to use the contract's own types instead. The schemas it uses come too, such as OrderLine.");
        var schemas = await GuideInViewAsync(GuideRecorder.Named<RadioButton>(view, "OpenAPI schemas"));
        recorder.Focus(40, schemas);
        await recorder.Click(schemas);
        var list = GuideRecorder.Named<ListBox>(view, "Schemas");
        var order = Descendants<CheckBox>(list).First(box => box.DataContext is SchemaChoice { Name: "Order" });
        recorder.Focus(20, schemas, list);
        await recorder.Click(order);
        await recorder.Until(() => !generator.IsGenerating && generator.Preview.Contains("OrderLine", StringComparison.Ordinal), "the schemas' code");
        recorder.Focus(code, 10);
        await recorder.Hold(1.5);
        GuideScrollTo(code, generator.Preview.Contains("record OrderLine", StringComparison.Ordinal) ? "record OrderLine" : "OrderLine");
        await recorder.Hold(2);

        // Off camera.
        await generator.CloseCommand.ExecuteAsync(null);
        await Idle();
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The API client, open in a document with the tool windows pinned away so it has the window's width.</summary>
    private static async Task<ApiClientViewModel> GuideApiClientAsync(GuideStage stage, GuideRecorder recorder)
    {
        if (!recorder.FindAll<ApiClientPane>().Any())
        {
            await stage.Shell.OpenApiClientCommand.ExecuteAsync(null);
            await GuideWaitAsync(() => recorder.FindAll<ApiClientPane>().Any(), "the API client");
        }
        var manager = (DockingManager)stage.Window.FindName("DockManager");
        foreach (var anchorable in manager.Layout.Descendents().OfType<LayoutAnchorable>().ToList())
            if (anchorable.IsVisible && !anchorable.IsAutoHidden) anchorable.ToggleAutoHide();
        await Idle();
        return (ApiClientViewModel)recorder.Find<ApiClientPane>().DataContext;
    }

    /// <summary>Imports the practice contract off camera, unless an earlier scene did.</summary>
    private static async Task GuideImportAsync(GuideStage stage, ApiClientViewModel api)
    {
        if (api.Tree.Any(node => node.Name == GuideApi)) return;
        stage.Dialogs.Files.Enqueue(Path.Combine(stage.Practice, "orders.json"));
        await api.ImportFileCommand.ExecuteAsync(null);
        await GuideWaitAsync(() => api.Tree.Any(node => node.Name == GuideApi), "the import");
    }

    /// <summary>Starts the mock server off camera on the contract's port, unless an earlier scene did.</summary>
    private static async Task GuideMockAsync(ApiClientViewModel api)
    {
        var mock = api.MockServer;
        if (mock.IsRunning) return;
        await mock.OpenCommand.ExecuteAsync(null);
        mock.Import.Collection = mock.Import.Collections.First(collection => collection.Name == GuideApi);
        await mock.Import.MockFromOpenApiCommand.ExecuteAsync(null);
        mock.Settings.ShouldUseFreePort = false;
        mock.Settings.Port = GuideMockPort;
        await mock.StartCommand.ExecuteAsync(null);
        await GuideWaitAsync(() => mock.IsRunning, "the mock server");
        await mock.CloseCommand.ExecuteAsync(null);
        await Idle();
    }

    private static async Task GuideWaitAsync(Func<bool> condition, string what, double seconds = 60)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(seconds)) throw new TimeoutException($"Waited {seconds} s for {what}.");
            await Task.Delay(50);
        }
        await Idle();
    }

    private static TreeViewItem GuideTreeItem(GuideRecorder recorder, string name) =>
        recorder.Find<TreeViewItem>(item => item.DataContext is ApiTreeNode node && node.Name == name);

    /// <summary>The row of a tree item itself, without the items under it.</summary>
    private static FrameworkElement GuideHeader(TreeViewItem item) => item.Template.FindName("PART_Header", item) as FrameworkElement ?? item;

    private static ToggleButton GuideExpander(GuideRecorder recorder, string name) => Descendants<ToggleButton>(GuideTreeItem(recorder, name)).First();

    /// <summary>Double-clicks a request in the tree, expanding its folder first if it is closed.</summary>
    private static async Task GuideOpenAsync(GuideRecorder recorder, ApiClientViewModel api, string name, string? folder = null)
    {
        if (folder is not null && GuideTreeItem(recorder, folder) is { IsExpanded: false } closed)
        {
            await recorder.Click(Descendants<ToggleButton>(closed).First());
        }
        var item = GuideTreeItem(recorder, name);
        var node = (ApiTreeNode)item.DataContext;
        await recorder.DoubleClick(GuideHeader(item), () => api.OpenNodeCommand.Execute(node));
        await recorder.Until(() => api.SelectedTab?.Name == name, "the request to open");
    }

    /// <summary>One of the request's section tabs, such as Body or Auth.</summary>
    private static RadioButton GuideSection(GuideRecorder recorder, string name) =>
        recorder.Find<RadioButton>(button => button.Content as string == name && button.DataContext is ApiRequestTabViewModel);

    private static bool GuideInSidebar(FrameworkElement element) => element.DataContext is ApiClientViewModel;

    private static FrameworkElement GuideRow(GuideRecorder recorder, string key) =>
        recorder.Find<Grid>(grid => grid.Name == "Row" && grid.DataContext is KeyValueRowViewModel { Key: var name } && name == key);

    private static TextBox GuideRowValue(GuideRecorder recorder, string key) => GuideRecorder.Named<TextBox>(GuideRow(recorder, key), "Value");

    private static CheckBox GuideRowEnabled(GuideRecorder recorder, string key) => GuideRecorder.Named<CheckBox>(GuideRow(recorder, key), "Enabled");

    private static async Task GuideSendAsync(GuideRecorder recorder, ApiClientViewModel api)
    {
        var tab = api.SelectedTab!;
        var before = tab.Response;
        var send = recorder.Find<Button>(button => button.Command == tab.SendCommand && button.IsVisible);
        recorder.Focus((Rect?)null);
        await recorder.Click(send, 0.4);
        await recorder.Until(() => !tab.SendCommand.IsRunning && tab.Response is not null && tab.Response != before, "the response");
    }

    /// <summary>Opens the mock server, selects the newest request it received for <paramref name="path"/>, and shows its headers.</summary>
    private static async Task GuideShowLoggedAsync(GuideRecorder recorder, ApiClientViewModel api, string path)
    {
        var mock = api.MockServer;
        await recorder.Click(recorder.Find<Button>(button => button.Command == mock.OpenCommand));
        await recorder.Until(() => recorder.FindAll<MockServerView>().Any(), "the mock server");
        var view = recorder.Find<MockServerView>();
        var log = GuideRecorder.Named<ListBox>(view, "Requests received");
        bool Match(MockLogEntryViewModel entry) => entry.Target == path || entry.Target.StartsWith(path + "?", StringComparison.Ordinal);
        // The log shows a request a moment after the panel opens; the video starts once it is there.
        await GuideWaitAsync(() => mock.Log.Entries.Any(Match) && log.ItemContainerGenerator.ContainerFromItem(mock.Log.Entries.Last(Match)) is not null, "the request in the log");
        recorder.Focus(20, log.Parent as FrameworkElement ?? log);
        await recorder.Hold(1.2);
        var entry = mock.Log.Entries.Last(Match);
        var item = (FrameworkElement)log.ItemContainerGenerator.ContainerFromItem(entry);
        await recorder.Click(item, () => mock.Log.Selected = entry);
        await recorder.Hold(3);
        await recorder.Click(Descendants<Button>(view).First(button => button.Command == mock.CloseCommand), 0.5);
        await recorder.Until(() => !mock.IsOpen, "the mock server to close");
    }

    /// <summary>One of the response's section tabs. Body, Tests and Headers are names of request sections too, so these are told apart by what they choose.</summary>
    private static RadioButton GuideResponseSection(GuideRecorder recorder, string name) =>
        recorder.Find<RadioButton>(button => button.Content as string == name && button.DataContext is ApiRequestTabViewModel
            && BindingOperations.GetBinding(button, ToggleButton.IsCheckedProperty)?.Path.Path == nameof(ApiRequestTabViewModel.ResponseSection));

    /// <summary>The bar above the response: its status, time, size, test count and sections.</summary>
    private static FrameworkElement GuideResponseBar(GuideRecorder recorder) => GuideAncestor<Border>(GuideResponseSection(recorder, "Body"));

    /// <summary>The left of the bar above the response: its status, time, size and test count, and its sections.</summary>
    private static FrameworkElement GuideResponseStatus(GuideRecorder recorder) => (FrameworkElement)VisualTreeHelper.GetParent(GuideResponseSection(recorder, "Body"));

    /// <summary>Where an element is in the window, at most <paramref name="width"/> wide from its left: for a wide box whose text is at its left.</summary>
    private static Rect GuideArea(GuideStage stage, FrameworkElement element, double width = double.PositiveInfinity) =>
        new(element.TranslatePoint(new Point(0, 0), (UIElement)stage.Window.Content), new Size(Math.Min(width, element.ActualWidth), element.ActualHeight));

    /// <summary>How far a text box's text reaches from its left.</summary>
    private static double GuideTextWidth(TextBox box) => box.GetRectFromCharacterIndex(box.Text.Length).Right + 12;

    /// <summary>Shows the smallest part of the window that holds all the areas.</summary>
    private static void GuideFocus(GuideRecorder recorder, double margin, params Rect[] areas)
    {
        var area = areas.Aggregate(Rect.Union);
        area.Inflate(margin, margin);
        recorder.Focus(area);
    }

    /// <summary>The response's Tests tab: each test's result and each value captured.</summary>
    private static FrameworkElement GuideResponseChecks(GuideRecorder recorder, ApiRequestTabViewModel tab) =>
        recorder.Find<ContentControl>(control => tab.Response is not null && ReferenceEquals(control.Content, tab.Response) && control.ContentTemplate is not null);

    /// <summary>The rows of the request's tests, or of its captures.</summary>
    private static List<Grid> GuideCheckRows<T>(GuideRecorder recorder) => recorder.FindAll<Grid>(grid => grid.Name == "Row" && grid.DataContext is T).ToList();

    private static Button GuideSaveButton(GuideRecorder recorder) =>
        recorder.Find<Button>(button => button.Content as string == "Save" && button.DataContext is ApiRequestTabViewModel);

    private static T GuideAncestor<T>(DependencyObject element) where T : DependencyObject
    {
        for (var parent = VisualTreeHelper.GetParent(element); parent is not null; parent = VisualTreeHelper.GetParent(parent))
            if (parent is T found) return found;
        throw new InvalidOperationException($"No {typeof(T).Name} holds the element.");
    }

    /// <summary>The item of the response's Tree view for a JSON path, such as $[0].region.</summary>
    private static TreeViewItem GuideJsonItem(GuideRecorder recorder, string path) =>
        recorder.Find<TreeViewItem>(item => item.DataContext is JsonTreeNode node && node.Path == path);

    private static async Task GuideExpandJsonAsync(GuideRecorder recorder, string path)
    {
        var item = GuideJsonItem(recorder, path);
        if (!item.IsExpanded) await recorder.Click(Descendants<ToggleButton>(item).First());
    }

    /// <summary>Types into the text box of an editable drop-down.</summary>
    private static Task GuideTypeAsync(GuideRecorder recorder, ComboBox box, string text, int perFrame = 2) =>
        recorder.Type((TextBox)box.Template.FindName("PART_EditableTextBox", box), text, perFrame);

    /// <summary>Scrolls the element into view, so the camera can be pointed at it.</summary>
    private static async Task<T> GuideInViewAsync<T>(T element) where T : FrameworkElement
    {
        element.BringIntoView();
        await Idle();
        return element;
    }

    /// <summary>A list's item for <paramref name="item"/>, scrolled into view.</summary>
    private static FrameworkElement GuideContainer(ListBox list, object item)
    {
        list.ScrollIntoView(item);
        list.UpdateLayout();
        return list.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement ?? throw new InvalidOperationException("The list does not show the item.");
    }

    /// <summary>Points at the element and shows <paramref name="text"/> under it, as its tool tip does when the pointer rests there.</summary>
    private static async Task GuideToolTipAsync(GuideRecorder recorder, FrameworkElement element, string text, double weight)
    {
        await recorder.PointAt(element, 0.5);
        var tip = new ToolTip { Content = text, PlacementTarget = element, Placement = PlacementMode.Bottom, VerticalOffset = 4 };
        tip.IsOpen = true;
        await Idle();
        recorder.Focus(40, element, tip);
        await recorder.Hold(weight);
        tip.IsOpen = false;
    }

    /// <summary>Off camera: shows an open request's parameters and response body again, as a newly opened one does.</summary>
    private static void GuideResetTab(ApiClientViewModel api, string name)
    {
        foreach (var tab in api.Tabs.Where(tab => tab.Name == name))
        {
            tab.Section = ApiSections.Params;
            tab.ResponseSection = ApiSections.Body;
        }
    }

    /// <summary>A saved request of the practice collection, as it is saved.</summary>
    private static ApiRequest GuideRequest(ApiClientViewModel api, string name) =>
        api.Tree.SelectMany(node => node.Descendants()).First(node => node.IsRequest && node.Collection.Name == GuideApi && node.Name == name).Request!;

    /// <summary>Opens a request off camera, or selects its tab.</summary>
    private static async Task<ApiRequestTabViewModel> GuideTabAsync(ApiClientViewModel api, string name)
    {
        api.OpenNodeCommand.Execute(api.Tree.SelectMany(node => node.Descendants()).First(node => node.IsRequest && node.Collection.Name == GuideApi && node.Name == name));
        await GuideWaitAsync(() => api.SelectedTab?.Name == name, "the request " + name);
        return api.SelectedTab!;
    }

    /// <summary>
    /// What the checks scene leaves, set up off camera unless it ran: List orders tests its status and the first order's region and
    /// captures orderId, which is in the collection's variables, and Get an order asks for {{orderId}}.
    /// </summary>
    private static async Task GuideChecksAsync(ApiClientViewModel api)
    {
        if (GuideRequest(api, "List orders").Captures.Count == 0)
        {
            var list = await GuideTabAsync(api, "List orders");
            list.Checks.Add(new ResponseTest { Subject = TestSubject.Status, Operator = TestOperator.Equals, Expected = "200" });
            list.Checks.Add(new ResponseTest { Subject = TestSubject.JsonValue, Target = "$[0].region", Operator = TestOperator.Equals, Expected = "North" });
            list.Checks.Add(new ResponseCapture { Variable = "orderId", Source = CaptureSource.JsonValue, Expression = "$[0].id" });
            await list.SendCommand.ExecuteAsync(null);
            await api.SaveTabAsync(list, saveAs: false);
            GuideResetTab(api, "List orders");
        }
        if (GuideRequest(api, "Get an order").PathParameters.All(parameter => parameter.Value != "{{orderId}}"))
        {
            var get = await GuideTabAsync(api, "Get an order");
            get.Address.PathParameters.Rows.First(row => row.Key == "id").Value = "{{orderId}}";
            await api.SaveTabAsync(get, saveAs: false);
        }
        await Idle();
    }

    /// <summary>Right-clicks a folder in the sidebar and chooses Run.</summary>
    private static async Task<ApiRunnerViewModel> GuideRunnerAsync(GuideRecorder recorder, ApiClientViewModel api, string folder)
    {
        var item = GuideTreeItem(recorder, folder);
        recorder.Focus(60, recorder.Named<TreeView>("Collections"));
        await recorder.RightClick(GuideHeader(item), item);
        recorder.Focus(30, GuideHeader(item), item.ContextMenu!);
        await recorder.Hold(0.5);
        var run = recorder.Find<MenuItem>(menu => menu.Header as string == "Run…");
        await recorder.Click(run, () => GuideInvoke(run));
        await recorder.Until(() => api.Runner is not null && recorder.FindAll<ApiRunnerView>().Any(), "the runner");
        return api.Runner!;
    }

    /// <summary>Opens Tools › Check API against OpenAPI… from the window's menu.</summary>
    private static async Task<ApiContractViewModel> GuideContractAsync(GuideStage stage, GuideRecorder recorder)
    {
        var tools = recorder.Find<MenuItem>(item => item.Header as string == "_Tools");
        recorder.Focus(tools, 60);
        await recorder.Click(tools, 0.5);
        var item = recorder.Find<MenuItem>(menu => menu.Header as string == "Check API against OpenAPI…");
        recorder.Focus(30, tools, item);
        await recorder.Hold(0.6);
        await recorder.Click(item, () => { GuideInvoke(item, wait: 0); tools.IsSubmenuOpen = false; GuidePump(400); }, 0.3);
        recorder.Focus((Rect?)null);
        await recorder.Until(() => stage.Shell.ApiContract is { IsOpen: true } && recorder.FindAll<ApiContractOverlay>().Any(), "the contract check");
        return stage.Shell.ApiContract!;
    }

    private static async Task GuideCheckContractAsync(GuideRecorder recorder, ApiContractViewModel contract, Button check)
    {
        var before = contract.Report;
        await recorder.Click(check, 0.5);
        await recorder.Until(() => contract.Report is not null && contract.Report != before && !contract.IsChecking, "the check");
    }

    /// <summary>Shows the check's summary and requests, then selects one and shows what was found for it.</summary>
    private static async Task GuideContractRowAsync(GuideRecorder recorder, ApiContractViewModel contract, FrameworkElement overlay, string name, double weight)
    {
        var list = GuideRecorder.Named<ListBox>(overlay, "Requests");
        var chips = Descendants<ToggleButton>(overlay).First(button => button.Content as string == contract.ErrorsText);
        var row = contract.Rows.First(result => result.Name == name);
        var item = GuideContainer(list, row);
        recorder.Focus(20, chips, list);
        await recorder.Hold(1.5);
        await recorder.Click(item, () => ((ListBoxItem)item).IsSelected = true);
        await recorder.Until(() => contract.SelectedRow == row, "the request's result");
        var card = GuideAncestor<Border>(recorder.Find<TextBlock>(text => text.Text == row.Url && text.ToolTip as string == row.Url));
        recorder.Focus(20, chips, item, card);
        await recorder.Hold(weight);
    }

    /// <summary>
    /// Keeps the real mouse out of a scene until it ends: resting over the window, it would open tool tips no step asked
    /// for. The window itself does not see the mouse meanwhile; the steps press controls through UI Automation. A tool
    /// tip the mouse opened in an earlier scene is closed.
    /// </summary>
    private static IDisposable GuideNoHover(GuideStage stage)
    {
        var root = (UIElement)stage.Window.Content;
        var was = root.IsHitTestVisible;
        root.IsHitTestVisible = false;
        Mouse.Synchronize();
        var tips = PresentationSource.CurrentSources.OfType<HwndSource>()
            .Where(source => !source.IsDisposed && source.RootVisual is not null)
            .SelectMany(source => Descendants<ToolTip>(source.RootVisual))
            .Where(tip => tip.IsOpen).ToArray();
        foreach (var tip in tips) tip.IsOpen = false;
        if (tips.Length > 0) GuidePump(400);
        return new GuideUndo(() => { root.IsHitTestVisible = was; Mouse.Synchronize(); });
    }

    private sealed class GuideUndo(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }

    /// <summary>Lets the window run for a while inside a step's action: a list or menu that closes fades out first, and the step keeps its frame right after the action.</summary>
    private static void GuidePump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    /// <summary>Presses a menu item through UI Automation, then waits for its menu to fade out.</summary>
    private static void GuideInvoke(FrameworkElement element, int wait = 400)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(element) ?? throw new InvalidOperationException($"{element.GetType().Name} cannot be pressed.");
        ((IInvokeProvider)(peer.GetPattern(PatternInterface.Invoke) ?? throw new InvalidOperationException($"{element.GetType().Name} cannot be invoked."))).Invoke();
        if (wait > 0) GuidePump(wait);
    }

    /// <summary>Chooses an item of a drop-down list as <see cref="GuideRecorder.Choose"/> does, but keeps the choice's frame once the list has faded out.</summary>
    private static async Task GuideChooseAsync(GuideRecorder recorder, ComboBox box, string label, double weight = 0.8)
    {
        await recorder.Click(box, () => box.IsDropDownOpen = true, 0.7);
        var item = recorder.FindAll<ComboBoxItem>(item => ItemsControl.ItemsControlFromItemContainer(item) == box && (item.Content as string ?? Descendants<TextBlock>(item).FirstOrDefault()?.Text) == label).FirstOrDefault()
            ?? throw new InvalidOperationException($"The list has no item '{label}'.");
        await recorder.Click(item, () => { box.SelectedItem = box.ItemContainerGenerator.ItemFromContainer(item); box.IsDropDownOpen = false; GuidePump(400); }, weight);
    }

    /// <summary>Scrolls the editor so the line with <paramref name="text"/> is in view.</summary>
    private static void GuideScrollTo(TextEditor editor, string text)
    {
        var at = editor.Text.IndexOf(text, StringComparison.Ordinal);
        if (at >= 0) editor.ScrollToLine(editor.Document.GetLineByOffset(at).LineNumber);
    }
}
