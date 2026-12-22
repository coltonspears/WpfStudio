using System.Text.Json;
using System.Windows.Threading;
using WpfStudio.Api.Contract;
using WpfStudio.Api.History;
using WpfStudio.Api.Models;
using WpfStudio.Api.Storage;
using WpfStudio.App.Features.Api;
using WpfStudio.App.Features.ApiContract;
using WpfStudio.Core.Net;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Tools › Check API against OpenAPI…: the dropdowns, a check from the history, the filter chips, the exports and the choices kept
/// for the solution. Nothing is sent: every response comes from the history the test writes.
/// </summary>
public sealed class ApiContractViewModelTests : IAsyncLifetime
{
    private const string Pets = """
        openapi: 3.1.0
        info:
          title: Pets
          version: 1.0.0
        paths:
          /pets:
            post:
              operationId: addPet
              summary: Add a pet
              responses:
                '201':
                  description: Added
          /pets/{petId}:
            get:
              operationId: getPet
              summary: One pet
              parameters:
                - name: petId
                  in: path
                  required: true
                  schema:
                    type: integer
              responses:
                '200':
                  description: The pet
                  content:
                    application/json:
                      schema:
                        type: object
                        required: [id, name]
                        properties:
                          id:
                            type: integer
                          name:
                            type: string
            delete:
              operationId: deletePet
              summary: Remove a pet
              responses:
                '204':
                  description: Gone
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "WpfStudio-ApiContractTests-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeDesktop _desktop = new();
    private readonly StudioWebProxy _proxy = new(ProxyConfiguration.Direct);
    private readonly List<ApiClientViewModel> _clients = [];
    private readonly ApiContractTestHost _host;

    public ApiContractViewModelTests() => _host = new ApiContractTestHost(Path.Combine(_root, "solution", "Shop.sln"));

    private string Solution => Path.Combine(_root, "solution");
    private string Described => Path.Combine(Solution, "Shop.Api", "openapi.yaml");
    private ApiStore Store() => new(Path.Combine(_root, "api"), PlainSecretProtector.Instance);

    private static ApiCollection Shop()
    {
        var collection = new ApiCollection { Name = "Shop", Variables = [new("baseUrl", "http://127.0.0.1:9")] };
        collection.Requests.Add(new ApiRequest { Name = "Get Rex", Url = "{{baseUrl}}/pets/1" });
        collection.Requests.Add(new ApiRequest { Name = "Get Tom", Url = "{{baseUrl}}/pets/2" });
        collection.Requests.Add(new ApiRequest { Name = "Add pet", Method = "POST", Url = "{{baseUrl}}/pets" });
        return collection;
    }

    /// <summary>The API client over the test's store, with the collections saved and a response in the history for each GET.</summary>
    private async Task<ApiClientViewModel> ClientAsync(params ApiCollection[] collections)
    {
        var store = Store();
        foreach (var collection in collections) await store.SaveCollectionAsync(collection);
        var client = new ApiClientViewModel(store, _proxy, _dialogs, _dialogs, _desktop, _desktop);
        _clients.Add(client);
        foreach (var request in collections.SelectMany(collection => collection.Requests).Where(request => request.Method == "GET"))
        {
            var body = request.Name == "Get Rex" ? """{"id":1,"name":"Rex"}""" : """{"id":"two"}""";
            await client.ResponseHistory.SaveAsync(new ResponseHistoryFile
            {
                RequestId = request.Id,
                Entries = [new ResponseRecord { StatusCode = 200, MediaType = "application/json", Body = body, ReceivedAt = DateTimeOffset.Now }],
            });
        }
        return client;
    }

    private ApiContractViewModel Overlay(ApiClientViewModel client) =>
        new(_host, new ApiContractService(client, Store().LoadSpecificationAsync), Path.Combine(_root, "data"));

    private async Task<ApiContractViewModel> OpenAsync(params ApiCollection[] collections)
    {
        var overlay = Overlay(await ClientAsync(collections));
        await overlay.OpenAsync();
        return overlay;
    }

    [Fact]
    public async Task OpeningFillsTheDropdownsAndFindsTheSolutionsDescriptions()
    {
        var overlay = await OpenAsync(Shop());

        Assert.True(overlay.IsOpen);
        Assert.Equal([true], _host.Overlays);
        Assert.True(overlay.HasCollections);
        Assert.Equal("Shop", Assert.Single(overlay.Collections).Name);
        Assert.Same(overlay.Collections[0], overlay.SelectedCollection);
        var found = Assert.Single(overlay.Descriptions);
        Assert.Equal(Path.Combine("Shop.Api", "openapi.yaml"), found.Text);
        Assert.Equal(Described, found.Path);
        Assert.Same(found, overlay.SelectedDescription);
        Assert.Equal("No environment", overlay.SelectedEnvironment!.Name);
        Assert.Same(overlay.SourceChoices[0], overlay.SelectedSource);
        Assert.False(overlay.IsSending);
        Assert.False(overlay.IncludeUnsafe);
        Assert.True(overlay.CheckCommand.CanExecute(null));
        Assert.False(overlay.HasReport);
        Assert.False(overlay.ExportMarkdownCommand.CanExecute(null));
    }

    [Fact]
    public async Task WithNoCollectionThereIsNothingToCheck()
    {
        var overlay = await OpenAsync();

        Assert.False(overlay.HasCollections);
        Assert.Null(overlay.SelectedCollection);
        Assert.False(overlay.CheckCommand.CanExecute(null));
        await overlay.CheckCommand.ExecuteAsync(null);
        Assert.False(overlay.HasReport);
    }

    [Fact]
    public Task CheckingFromTheHistoryListsEachRequestWithItsFindings() => OnDispatcherAsync(async () =>
    {
        var overlay = await OpenAsync(Shop());

        await overlay.CheckCommand.ExecuteAsync(null);

        Assert.Null(overlay.Error);
        Assert.False(overlay.IsChecking);
        Assert.Equal("", overlay.Progress);
        var report = overlay.Report!;
        Assert.Equal(ApiContractSourceMode.History, report.Mode);
        Assert.Equal((1, 1, 1), (report.Passed, report.Failed, report.NotChecked));
        Assert.Equal("API contract check: " + report.Summary, Assert.Single(_host.Statuses));
        Assert.Equal(["Get Rex", "Get Tom", "Add pet"], overlay.AllRows.Select(row => row.Name));
        Assert.Equal(["Passed", "Failed", "Not checked"], overlay.AllRows.Select(row => row.OutcomeText));
        Assert.Equal(["Check", "Error", "Info"], overlay.AllRows.Select(row => row.Glyph));
        // The failed request is chosen first, so its findings show at once.
        var tom = overlay.SelectedRow!;
        Assert.Equal("Get Tom", tom.Name);
        Assert.Equal("GET /pets/{petId} · One pet", tom.Operation);
        Assert.Equal("200", tom.Status);
        Assert.Contains(tom.Findings, finding => finding.Where == "/id" && finding.Rule == "type" && finding.IsError);
        Assert.Contains(tom.Findings, finding => finding.Where == "/name" && finding.Rule == "required");
        Assert.Contains("No response in its history", overlay.AllRows[2].NotChecked, StringComparison.Ordinal);
        Assert.Equal("DELETE /pets/{petId}", Assert.Single(overlay.NotCalled).Label);
        Assert.False(overlay.AllCalled);
        Assert.Equal(["Errors (1)", "Warnings (1)", "Passed (1)", "Not called (1)"], new[] { overlay.ErrorsText, overlay.WarningsText, overlay.PassedText, overlay.NotCalledText });
        Assert.True(overlay.ExportMarkdownCommand.CanExecute(null));
    });

    [Fact]
    public async Task TheChipsFilterTheListAndKeepTheSelectionWhenTheyCan()
    {
        var overlay = await OpenAsync(Shop());
        await overlay.CheckCommand.ExecuteAsync(null);
        var tom = overlay.SelectedRow;

        overlay.ShowPassed = false;
        Assert.Equal(["Get Tom", "Add pet"], overlay.Rows.Select(row => row.Name));
        Assert.Same(tom, overlay.SelectedRow);

        overlay.ShowErrors = false;
        Assert.Equal(["Add pet"], overlay.Rows.Select(row => row.Name));
        Assert.Equal("Add pet", overlay.SelectedRow!.Name);

        overlay.ShowWarnings = false;
        Assert.Empty(overlay.Rows);
        Assert.Null(overlay.SelectedRow);
        Assert.True(overlay.HasNoVisibleRows);
        Assert.Equal(3, overlay.AllRows.Count);
    }

    [Fact]
    public async Task AnImportedCollectionOffersItsDescriptionFirst()
    {
        Directory.CreateDirectory(Path.Combine(_root, "elsewhere"));
        var imported = Path.Combine(_root, "elsewhere", "pets.yaml");
        await File.WriteAllTextAsync(imported, Pets);
        var fromFile = Shop();
        fromFile.Name = "From a file";
        fromFile.Source = new ApiSource { Format = "OpenAPI 3.1.0", Location = imported };
        var fromAddress = Shop();
        fromAddress.Name = "From an address";
        fromAddress.Source = new ApiSource { Format = "OpenAPI 3.1.0", Location = "https://example.test/pets/openapi.yaml?version=2" };
        await Store().SaveSpecificationAsync(fromAddress.Id, Pets);
        var fromSwagger = Shop();
        fromSwagger.Name = "From Swagger";
        fromSwagger.Source = new ApiSource { Format = "Swagger 2.0", Location = imported };

        var overlay = await OpenAsync(fromFile, fromAddress, fromSwagger);

        overlay.SelectedCollection = overlay.Collections.Single(collection => collection.Name == "From a file");
        Assert.Equal(["Imported from pets.yaml", Path.Combine("Shop.Api", "openapi.yaml")], overlay.Descriptions.Select(choice => choice.Text));
        Assert.Equal(imported, overlay.SelectedDescription!.Path);

        // The address is never fetched: the copy kept at import is read, and the query is not shown.
        overlay.SelectedCollection = overlay.Collections.Single(collection => collection.Name == "From an address");
        var copy = overlay.Descriptions[0];
        Assert.Equal(("Imported copy of https://example.test/pets/openapi.yaml", ApiContractDescriptionKind.ImportedCopy, (string?)null), (copy.Text, copy.Kind, copy.Path));
        Assert.Same(copy, overlay.SelectedDescription);
        await overlay.CheckCommand.ExecuteAsync(null);
        Assert.Null(overlay.Error);
        Assert.Equal(copy.Text, overlay.Report!.Description);
        Assert.Equal(1, overlay.Report.Passed);

        // Only OpenAPI 3 is checked, so a Swagger import offers the solution's descriptions alone.
        overlay.SelectedCollection = overlay.Collections.Single(collection => collection.Name == "From Swagger");
        Assert.Equal([Path.Combine("Shop.Api", "openapi.yaml")], overlay.Descriptions.Select(choice => choice.Text));
    }

    [Fact]
    public async Task ADescriptionThatCannotBeReadSaysWhy()
    {
        var swagger = Path.Combine(_root, "elsewhere", "swagger.json");
        Directory.CreateDirectory(Path.GetDirectoryName(swagger)!);
        await File.WriteAllTextAsync(swagger, """{"swagger":"2.0","info":{"title":"Old","version":"1"},"paths":{}}""");
        var overlay = await OpenAsync(Shop());
        _host.Descriptions.Enqueue(swagger);

        await overlay.BrowseCommand.ExecuteAsync(null);
        Assert.Equal("swagger.json", overlay.SelectedDescription!.Text);
        await overlay.CheckCommand.ExecuteAsync(null);

        Assert.StartsWith("The description could not be read:", overlay.Error, StringComparison.Ordinal);
        Assert.False(overlay.HasReport);
        Assert.False(overlay.IsChecking);
        Assert.Empty(_host.Statuses);
    }

    [Fact]
    public async Task BrowseTakesOnlyDescriptionFiles()
    {
        var overlay = await OpenAsync(Shop());
        _host.Descriptions.Enqueue(Path.Combine(_root, "notes.txt"));

        await overlay.BrowseCommand.ExecuteAsync(null);

        Assert.Contains("notes.txt is not a .json, .yaml or .yml file", overlay.Error, StringComparison.Ordinal);
        Assert.Single(overlay.Descriptions);
        Assert.Equal(Solution, Assert.Single(_host.DescriptionFolders));

        // Cancelling the dialog changes nothing.
        await overlay.BrowseCommand.ExecuteAsync(null);
        Assert.Single(overlay.Descriptions);
    }

    [Fact]
    public async Task ReopeningKeepsWhatWasChosenButNotSendingChanges()
    {
        var browsed = Path.Combine(_root, "elsewhere", "pets.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(browsed)!);
        await File.WriteAllTextAsync(browsed, Pets);
        var overlay = await OpenAsync(Shop());
        _host.Descriptions.Enqueue(browsed);
        await overlay.BrowseCommand.ExecuteAsync(null);
        overlay.SelectedSource = overlay.SourceChoices[1];
        overlay.IncludeUnsafe = true;
        Assert.True(overlay.IsSending);
        overlay.CloseCommand.Execute(null);

        await overlay.OpenAsync();

        Assert.Equal(browsed, overlay.SelectedDescription!.Path);
        Assert.Equal(2, overlay.Descriptions.Count);
        Assert.Same(overlay.SourceChoices[1], overlay.SelectedSource);
        Assert.False(overlay.IncludeUnsafe);
        Assert.Equal([true, false, true], _host.Overlays);
    }

    [Fact]
    public async Task TheChoicesAreKeptForTheSolutionButSendingChangesIsNot()
    {
        var local = new ApiEnvironment { Name = "Local", Variables = [new("baseUrl", "http://127.0.0.1:9")] };
        await Store().SaveEnvironmentsAsync(new EnvironmentFile { Environments = [local] });
        var browsed = Path.Combine(_root, "elsewhere", "pets.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(browsed)!);
        await File.WriteAllTextAsync(browsed, Pets);
        var shop = Shop();
        var client = await ClientAsync(shop);
        var first = Overlay(client);
        await first.OpenAsync();
        _host.Descriptions.Enqueue(browsed);
        await first.BrowseCommand.ExecuteAsync(null);
        first.SelectedEnvironment = first.Environments.Single(environment => environment.Name == "Local");
        first.IncludeUnsafe = true;
        await first.CheckCommand.ExecuteAsync(null);
        Assert.Equal("Local", first.Report!.Environment);
        first.CloseCommand.Execute(null);
        Assert.False(first.IsOpen);
        Assert.Equal([true, false], _host.Overlays);

        var second = Overlay(client);
        await second.OpenAsync();

        Assert.Equal(browsed, second.SelectedDescription!.Path);
        Assert.Equal("pets.yaml", second.SelectedDescription.Text);
        Assert.Equal("Local", second.SelectedEnvironment!.Name);
        Assert.Same(second.SourceChoices[0], second.SelectedSource);
        Assert.False(second.IncludeUnsafe);
    }

    [Fact]
    public async Task TheCheckExportsAsMarkdownAndJson()
    {
        var overlay = await OpenAsync(Shop());
        await overlay.CheckCommand.ExecuteAsync(null);
        var markdown = Path.Combine(_root, "check.md");
        var json = Path.Combine(_root, "check.json");
        _host.SavePaths.Enqueue(markdown);
        _host.SavePaths.Enqueue(json);

        await overlay.ExportMarkdownCommand.ExecuteAsync(null);
        await overlay.ExportJsonCommand.ExecuteAsync(null);

        Assert.Equal(["Shop contract check.md", "Shop contract check.json"], _host.SuggestedNames);
        Assert.StartsWith("# Shop against openapi.yaml", await File.ReadAllTextAsync(markdown), StringComparison.Ordinal);
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(json));
        Assert.Equal(ApiContractExport.JsonFormat, document.RootElement.GetProperty("format").GetString());
        Assert.Equal(3, document.RootElement.GetProperty("results").GetArrayLength());
        Assert.Equal("Saved the check to " + json, overlay.Status);

        // Cancelling the save dialog writes nothing.
        await overlay.ExportJsonCommand.ExecuteAsync(null);
        Assert.Equal(2, Directory.GetFiles(_root).Length);
    }

    /// <summary>On a dispatcher thread, as in the app, so the last report of the check's progress comes before its end and not after it.</summary>
    private static Task OnDispatcherAsync(Func<Task> action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await action(); completion.SetResult(); }
                catch (Exception exception) { completion.SetException(exception); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Described)!);
        await File.WriteAllTextAsync(Described, Pets);
        // Not an OpenAPI description, so the search passes it by.
        await File.WriteAllTextAsync(Path.Combine(Solution, "Shop.Api", "appsettings.json"), """{"Logging":{}}""");
    }

    public async Task DisposeAsync()
    {
        foreach (var client in _clients) await client.DisposeAsync();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    /// <summary>The shell's side: the solution, the dialogs' answers, and what the overlay told it.</summary>
    private sealed class ApiContractTestHost(string workspacePath) : IApiContractHost
    {
        public Queue<string> Descriptions { get; } = new();
        public List<string?> DescriptionFolders { get; } = [];
        public Queue<string> SavePaths { get; } = new();
        public List<string> SuggestedNames { get; } = [];
        public List<bool> Overlays { get; } = [];
        public List<string> Statuses { get; } = [];
        public string? WorkspacePath => workspacePath;
        public CancellationToken Lifetime => CancellationToken.None;
        public Task<string?> PickDescriptionAsync(string? initialFolder)
        {
            DescriptionFolders.Add(initialFolder);
            return Task.FromResult(Descriptions.TryDequeue(out var path) ? path : null);
        }
        public Task<string?> PickSavePathAsync(string title, string filter, string suggestedFileName)
        {
            SuggestedNames.Add(suggestedFileName);
            return Task.FromResult(SavePaths.TryDequeue(out var path) ? path : null);
        }
        public void OverlayChanged(bool open) => Overlays.Add(open);
        public void ReportStatus(string status) => Statuses.Add(status);
    }
}
