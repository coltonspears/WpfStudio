using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Models;
using WpfStudio.Api.Requests;
using WpfStudio.App.Features.Api;
using WpfStudio.Core.Net;

namespace WpfStudio.App.Tests;

/// <summary>
/// Shows every section of a request, every kind of body and sign-in, a response, a collection's settings and the mock
/// server in the real pane. The views name the parts of their view models in bindings, and a name that no longer fits is
/// neither a build error nor an exception, only a binding error.
/// </summary>
internal static class ApiRequestPaneCheck
{
    private static readonly string[] Sections = ["Params", "Headers", "Body", "Auth", "Tests", "Proxy", "Settings", "Docs"];
    private static readonly string[] ResponseSections = ["Body", "Tree", "Headers", "Cookies", "Details", "Tests", "History"];

    /// <summary>
    /// Fails on the first editor that does not show, and at the end on every binding error. The
    /// <paramref name="pane"/> already shows the API client, and <paramref name="idle"/> waits until the window has laid
    /// out and bound what changed.
    /// </summary>
    public static async Task ShowEveryEditorAsync(DependencyObject pane, ApiClientViewModel client, Func<Task> idle)
    {
        var errors = new BindingErrors();

        // Without the refresh, WPF reports binding errors only while a debugger is attached.
        PresentationTraceSources.Refresh();
        var trace = PresentationTraceSources.DataBindingSource;
        trace.Switch.Level = SourceLevels.Error;
        trace.Listeners.Add(errors);
        try
        {
            await BindAgainAsync(pane, idle);
            await ShowRequestAsync(pane, client, idle);
            await ShowCollectionSettingsAsync(client, idle);
            await ShowMockServerAsync(pane, client.MockServer, idle);
        }
        finally
        {
            trace.Listeners.Remove(errors);
        }

        Assert.True(errors.Messages.Count == 0, string.Join(Environment.NewLine, errors.Messages.Distinct()));
    }

    // What shows without a request was bound before the errors were listened for. Bound again, it reports them now.
    private static async Task BindAgainAsync(DependencyObject pane, Func<Task> idle)
    {
        var view = Descendants(pane).OfType<ApiClientPane>().First();
        view.DataContext = null;
        await idle();

        view.ClearValue(FrameworkElement.DataContextProperty);
        await idle();
    }

    private static async Task ShowRequestAsync(DependencyObject pane, ApiClientViewModel client, Func<Task> idle)
    {
        client.NewRequestCommand.Execute(null);
        var tab = client.SelectedTab ?? throw new InvalidOperationException("A new request did not open a tab.");
        tab.Address.Text = "https://api.example.com/{id}?limit={{limit}}";
        tab.Checks.AddTestCommand.Execute(null);
        tab.Checks.AddCaptureCommand.Execute(null);

        foreach (var section in Sections)
        {
            tab.Section = section;
            await idle();
        }

        await ShowSignInsAsync(pane, tab, idle);
        await ShowBodiesAsync(pane, tab, idle);
        await ShowResponseAsync(pane, tab, idle);

        // Nothing of the request is kept, so the question about saving it is not asked.
        tab.IsDirty = false;
        await client.CloseTabCommand.ExecuteAsync(tab);
        await idle();
    }

    private static async Task ShowSignInsAsync(DependencyObject pane, ApiRequestTabViewModel tab, Func<Task> idle)
    {
        tab.Section = "Auth";
        foreach (var kind in Enum.GetValues<AuthKind>())
        {
            tab.Auth.Kind = kind;
            await idle();
            AssertShown(pane, EditorOf(kind), kind);
        }

        tab.Auth.Kind = AuthKind.OAuth2;
        foreach (var grant in Enum.GetValues<OAuthGrant>())
        {
            tab.Auth.OAuth.Grant = grant;
            await idle();
        }
    }

    private static async Task ShowBodiesAsync(DependencyObject pane, ApiRequestTabViewModel tab, Func<Task> idle)
    {
        tab.Section = "Body";
        foreach (var mode in Enum.GetValues<BodyMode>())
        {
            tab.Body.Mode = mode;
            await idle();
            AssertShown(pane, EditorOf(mode), mode);
        }
    }

    private static async Task ShowResponseAsync(DependencyObject pane, ApiRequestTabViewModel tab, Func<Task> idle)
    {
        tab.Response = ApiResponseViewModel.From(new ApiResponse
        {
            StatusCode = 200,
            MediaType = "application/json",
            IsJson = true,
            Text = """{ "id": 1 }""",
            Pretty = """{ "id": 1 }""",
        });
        foreach (var section in ResponseSections)
        {
            tab.ResponseSection = section;
            await idle();
        }

        tab.ResponseSection = "Tree";
        await idle();
        await OpenTreeMenuAsync(pane, idle);
    }

    private static async Task OpenTreeMenuAsync(DependencyObject pane, Func<Task> idle)
    {
        var tree = Shown(pane, "Response as a tree") ?? throw new InvalidOperationException("The response's tree does not show.");
        var value = Descendants(tree).OfType<TreeViewItem>().First();
        var menu = value.ContextMenu ?? throw new InvalidOperationException("A value of the tree has no menu.");
        menu.PlacementTarget = value;
        menu.IsOpen = true;
        await idle();

        Assert.All(menu.Items.OfType<MenuItem>(), item => Assert.NotNull(item.Command));

        menu.IsOpen = false;
        await idle();
    }

    private static async Task ShowCollectionSettingsAsync(ApiClientViewModel client, Func<Task> idle)
    {
        client.CollectionSettings = new CollectionSettingsViewModel(
            new WeakReferenceMessenger(),
            new ApiCollection { Name = "Pets" },
            ProxyConfiguration.Direct);
        foreach (var section in new[] { "Variables", "Auth", "Proxy" })
        {
            client.CollectionSettings.Section = section;
            await idle();
        }

        client.CollectionSettings = null;
        await idle();
    }

    private static async Task ShowMockServerAsync(DependencyObject pane, MockServerViewModel mock, Func<Task> idle)
    {
        await mock.OpenCommand.ExecuteAsync(null);
        await mock.Routes.NewCommand.ExecuteAsync(null);
        await idle();
        AssertShown(pane, "Mock routes", "mock route");
        AssertShown(pane, "Response body", "mock route");

        mock.Routes.EditorSection = "Conditions";
        await idle();

        await mock.StartCommand.ExecuteAsync(null);
        using (var http = new HttpClient())
        {
            await http.GetStringAsync(mock.BaseAddress + "/items/1");
        }

        await UntilAsync(() => mock.Log.Entries.Count > 0, idle);
        mock.Log.Selected = mock.Log.Entries.First();
        await idle();
        AssertShown(pane, "Mock server address", "running mock server");

        await mock.StopCommand.ExecuteAsync(null);
        mock.Routes.DeleteCommand.Execute(null);
        await mock.CloseCommand.ExecuteAsync(null);
        await idle();
    }

    private static string? EditorOf(BodyMode mode) => mode switch
    {
        BodyMode.Json or BodyMode.Text or BodyMode.Xml => "Request body",
        BodyMode.File                                  => "Body file",
        BodyMode.GraphQL                               => "GraphQL query",
        BodyMode.Grpc                                  => "gRPC request message",
        _                                              => null,
    };

    private static string? EditorOf(AuthKind kind) => kind switch
    {
        AuthKind.Bearer => "Bearer token",
        AuthKind.Basic  => "User name",
        AuthKind.ApiKey => "API key name",
        AuthKind.OAuth2 => "Token URL",
        _               => null,
    };

    private static void AssertShown(DependencyObject pane, string? editor, object what)
    {
        if (editor is not null)
        {
            Assert.True(Shown(pane, editor) is not null, $"{what} does not show its editor, '{editor}'.");
        }
    }

    private static FrameworkElement? Shown(DependencyObject parent, string name) => Descendants(parent)
        .OfType<FrameworkElement>()
        .FirstOrDefault(element => element.IsVisible && AutomationProperties.GetName(element) == name);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static async Task UntilAsync(Func<bool> condition, Func<Task> idle)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "The mock server's log stayed empty.");
            await idle();
        }
    }

    private sealed class BindingErrors : TraceListener
    {
        public List<string> Messages { get; } = [];

        // WPF writes "System.Windows.Data Error: 40 : " first and then the message as a line.
        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message) => Messages.Add(message ?? "");
    }
}
