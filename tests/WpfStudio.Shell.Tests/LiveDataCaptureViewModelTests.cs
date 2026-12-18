using WpfStudio.App.Features.Inspection;
using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Shell.Tests;

public sealed class LiveDataCaptureViewModelTests
{
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "LiveDataCapture", "Shop");

    [Fact]
    public async Task UntickedValuesAndSecretsStayOutOfTheSavedFile()
    {
        var host = new Host();
        var review = new LiveDataCaptureViewModel();
        review.Open(Capture(), [Target()], null, host);

        Assert.True(review.IsOpen);
        Assert.Equal(["ApiToken"], review.RedactedNames);
        Assert.Equal("Views/DesignData/OrdersViewModel.xaml", review.DataPath);
        var title = Assert.Single(review.Rows, row => row.Name == "Title");
        var token = Assert.Single(review.Rows, row => row.Name == "ApiToken");
        Assert.True(token.Redacted);
        var omitted = Assert.Single(review.Rows, row => row.Name == "Save");
        Assert.False(omitted.CanInclude);
        var orders = Assert.Single(review.Rows, row => row.Name == "Orders");
        Assert.Contains("first 2 of 57", orders.Value, StringComparison.Ordinal);

        title.IsIncluded = false;
        Assert.True(review.SaveCommand.CanExecute(null));
        await review.SaveCommand.ExecuteAsync(null);

        var (path, file) = Assert.Single(host.Saved);
        Assert.Equal(Path.Combine(Project, "Views", "DesignData", "OrdersViewModel.xaml"), path);
        Assert.NotNull(file.Text);
        Assert.DoesNotContain("Weekly orders", file.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("s3cr3t", file.Text, StringComparison.Ordinal);
        Assert.Contains("Ada", file.Text, StringComparison.Ordinal);
        Assert.True(review.CanOpenInDesigner);
        Assert.Equal("saved", review.Status);
    }

    [Fact]
    public void WithoutAViewTheDataCanBeReadButNotSaved()
    {
        var review = new LiveDataCaptureViewModel();
        review.Open(Capture(), [], "No XAML file declares x:Class for OrdersView.", new Host());

        Assert.False(review.HasViews);
        Assert.False(review.SaveCommand.CanExecute(null));
        Assert.Equal("No XAML file declares x:Class for OrdersView.", review.Status);
        Assert.NotEmpty(review.Rows);
    }

    [Fact]
    public async Task APathOutsideTheProjectIsRefusedBeforeTheReview()
    {
        var host = new Host();
        var review = new LiveDataCaptureViewModel();
        review.Open(Capture(), [Target()], null, host);
        review.DataPath = "../Elsewhere/Orders.xaml";

        await review.SaveCommand.ExecuteAsync(null);

        Assert.Empty(host.Saved);
        Assert.Contains("inside the project folder", review.Status, StringComparison.Ordinal);
    }

    private static LiveDataCaptureTarget Target()
    {
        string view = Path.Combine(Project, "Views", "OrdersView.xaml");
        return new("Shop.Views.OrdersView", view, Path.Combine(Project, "Shop.csproj"), "Shop", null,
            Path.Combine(Project, "Views", "DesignData", "OrdersViewModel.xaml"));
    }

    private static LiveDataCaptureResult Capture()
    {
        static LiveDataValue Text(string value) => new(LiveDataKinds.Value, "System.String", "System.Private.CoreLib", value);
        var customer = new LiveDataValue(LiveDataKinds.Object, "Shop.Models.Customer", "Shop", CanConstruct: true,
            Members: [new("Name", "System.String", true, Text("Ada"))]);
        var orders = new LiveDataValue(LiveDataKinds.List, "System.Collections.ObjectModel.ObservableCollection<Shop.Models.Customer>", "System.ObjectModel",
            Items: [customer, customer with { Members = [new("Name", "System.String", true, Text("Grace"))] }], Count: 57, CanAdd: true);
        var root = new LiveDataValue(LiveDataKinds.Object, "Shop.ViewModels.OrdersViewModel", "Shop", CanConstruct: true, Members:
        [
            new("Title", "System.String", true, Text("Weekly orders")),
            new("ApiToken", "System.String", true, Text(""), Redacted: true),
            new("Orders", orders.Type!, false, orders),
            new("Save", "System.Windows.Input.ICommand", false, LiveDataValue.Omitted("Not read: commands are not data.")),
        ]);
        return new(new(1, "node-1"), true, root, ViewTypes: ["Shop.Views.OrdersView"], Redacted: ["ApiToken"]);
    }

    private sealed class Host : ILiveDataCaptureHost
    {
        public List<(string Path, LiveDataWriteResult File)> Saved { get; } = [];

        public Task<(IReadOnlyList<LiveDataCaptureTarget> Targets, string? Problem)> FindLiveDataTargetsAsync(IReadOnlyList<string> viewTypes, string? rootType, CancellationToken cancellationToken)
            => Task.FromResult<(IReadOnlyList<LiveDataCaptureTarget>, string?)>(([], null));

        public Task<LiveDataSaveOutcome> SaveLiveDataAsync(LiveDataCaptureTarget target, string dataPath, LiveDataWriteResult file, CancellationToken cancellationToken)
        {
            Saved.Add((dataPath, file));
            return Task.FromResult(new LiveDataSaveOutcome(true, "saved"));
        }

        public Task<string?> OpenLiveDataInDesignerAsync(string viewPath) => Task.FromResult<string?>(null);
    }
}
