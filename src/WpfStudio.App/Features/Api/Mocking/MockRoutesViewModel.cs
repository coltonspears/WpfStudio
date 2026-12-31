using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Api.Mocking;
using WpfStudio.Api.Models;

namespace WpfStudio.App.Features.Api;

/// <summary>
/// The mock server's routes and the editor of the selected one. Adding and removing is sent as a
/// <see cref="MockRoutesChangedMessage"/>; what is typed or switched in a route is sent by the route itself.
/// </summary>
public sealed partial class MockRoutesViewModel : ObservableRecipient
{
    private readonly IMockServerHost _host;

    internal MockRoutesViewModel(IMessenger messenger, IMockServerHost host)
        : base(messenger) => _host = host;

    /// <summary>
    /// The methods offered for a route.
    /// </summary>
    public IReadOnlyList<string> Methods { get; } =
        ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS", MockRouter.AnyMethod];

    /// <summary>
    /// The content types offered for a response.
    /// </summary>
    public IReadOnlyList<string> ContentTypes { get; } =
    [
        "application/json",
        "application/problem+json",
        "text/plain",
        "text/html",
        "application/xml",
        "text/xml",
        "text/csv",
        "application/octet-stream",
    ];

    /// <summary>
    /// The ways to choose one of a route's responses.
    /// </summary>
    public IReadOnlyList<Choice<MockResponseRule>> Rules { get; } =
    [
        new(MockResponseRule.First, "Always the selected first response"),
        new(MockResponseRule.Sequence, "Each response in turn"),
        new(MockResponseRule.ByHeader, "Chosen by the x-mock-response header"),
    ];

    /// <summary>
    /// The routes, in the order they are listed.
    /// </summary>
    public ObservableCollection<MockRouteViewModel> Items { get; } = [];

    /// <summary>
    /// The route that the editor shows.
    /// </summary>
    [ObservableProperty]
    public partial MockRouteViewModel? Selected { get; set; }

    /// <summary>
    /// What the editor shows of the route: "Responses" or "Conditions".
    /// </summary>
    [ObservableProperty]
    public partial string EditorSection { get; set; } = "Responses";

    [RelayCommand]
    private async Task NewAsync()
    {
        await _host.LoadAsync();
        Add(
        [
            new MockRoute
            {
                Method = "GET",
                Path = "/items/{id}",
                Responses = [NewJsonResponse(200, "OK", "{\n  \"id\": \"{{id}}\"\n}")],
            },
        ]);
    }

    [RelayCommand]
    private void Duplicate(MockRouteViewModel? route)
    {
        route ??= Selected;
        if (route is null)
        {
            return;
        }

        var model = route.ToModel();
        model.Id = ApiRequest.NewId();
        model.Source = "";
        var copy = new MockRouteViewModel(Messenger, model);
        Items.Insert(Items.IndexOf(route) + 1, copy);
        Selected = copy;
        Messenger.Send<MockRoutesChangedMessage>();
    }

    [RelayCommand]
    private void Delete(MockRouteViewModel? route)
    {
        route ??= Selected;
        if (route is null)
        {
            return;
        }

        var index = Items.IndexOf(route);
        Remove(route);
        Selected = Items.ElementAtOrDefault(Math.Min(index, Items.Count - 1));
        Messenger.Send<MockRoutesChangedMessage>();
    }

    [RelayCommand]
    private void AddResponse()
    {
        if (Selected is null)
        {
            return;
        }

        Selected.SelectedResponse = Selected.Add(NewJsonResponse(404, "Not found", "{\n  \"error\": \"Not found\"\n}"));
        if (Selected.Rule == MockResponseRule.First)
        {
            Selected.Rule = MockResponseRule.ByHeader;
        }

        Messenger.Send<MockRoutesChangedMessage>();
    }

    [RelayCommand]
    private void RemoveResponse()
    {
        if (Selected is { SelectedResponse: { } response })
        {
            Selected.Remove(response);
        }
    }

    /// <summary>
    /// Shows the saved routes.
    /// </summary>
    internal void Load(IEnumerable<MockRoute> routes)
    {
        foreach (var route in routes)
        {
            Items.Add(new MockRouteViewModel(Messenger, route));
        }

        Selected = Items.FirstOrDefault();
    }

    /// <summary>
    /// Adds routes at the end and selects the first of them.
    /// </summary>
    internal void Add(IReadOnlyList<MockRoute> routes)
    {
        var added = routes.Select(route => new MockRouteViewModel(Messenger, route)).ToList();
        foreach (var route in added)
        {
            Items.Add(route);
        }

        Selected = added.FirstOrDefault() ?? Selected;
        Messenger.Send<MockRoutesChangedMessage>();
    }

    /// <summary>
    /// How many routes were made from a collection or description.
    /// </summary>
    internal int CountFrom(string source) => Items.Count(route => route.Source == source);

    /// <summary>
    /// Removes the routes made from a collection or description, to make room for newer ones.
    /// </summary>
    internal void RemoveFrom(string source)
    {
        foreach (var route in Items.Where(route => route.Source == source).ToList())
        {
            Remove(route);
        }
    }

    internal List<MockRoute> ToModels() => Items.Select(route => route.ToModel()).ToList();

    // Inactive first, so that an edit of a removed route is no longer heard.
    private void Remove(MockRouteViewModel route)
    {
        route.IsActive = false;
        Items.Remove(route);
    }

    private static MockResponse NewJsonResponse(int statusCode, string name, string body) => new()
    {
        Name = name,
        StatusCode = statusCode,
        ContentType = "application/json",
        Body = body,
    };
}
