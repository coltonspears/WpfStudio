using WpfStudio.App.Features.Designer;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf;

namespace WpfStudio.Shell.Tests;

/// <summary>The sample data panel: what it asks the preview for, and what it keeps with the project.</summary>
public sealed class SampleDataViewModelTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("wpfstudio-sample-panel-").FullName;
    private readonly Host _host;
    private readonly SampleDataViewModel _panel;

    public SampleDataViewModelTests()
    {
        _host = new Host { SampleProjectDirectory = _directory };
        _panel = new SampleDataViewModel(_host);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void ChoosingAStateRedrawsTheViewWithIt()
    {
        Assert.Null(_panel.Settings);
        Assert.Equal("Sample data", _panel.Label);
        _panel.States.Single(choice => choice.State == PreviewSampleState.Empty).IsSelected = true;
        Assert.Equal(1, _host.Changes);
        Assert.Equal(PreviewSampleState.Empty, _panel.Settings!.State);
        Assert.Equal("Empty", _panel.Label);
        Assert.Single(_panel.States, choice => choice.IsSelected);

        _panel.ItemCount = 12;
        Assert.Equal((2, 12, "Empty, 12 items"), (_host.Changes, _panel.Settings.ItemCount, _panel.Label));
        _panel.ShuffleCommand.Execute(null);
        Assert.Equal((3, 1), (_host.Changes, _panel.Settings.Seed));

        Assert.True(_panel.ResetCommand.CanExecute(null));
        _panel.ResetCommand.Execute(null);
        Assert.Equal(4, _host.Changes);
        Assert.Null(_panel.Settings);
        Assert.Equal(PreviewSampleState.Typical, _panel.States.Single(choice => choice.IsSelected).State);
        Assert.False(_panel.ResetCommand.CanExecute(null));
    }

    [Fact]
    public async Task AMemberKeepsTheValuesWrittenForItUntilTheyAreCleared()
    {
        await _panel.LoadAsync(default);
        _panel.Show([Data(new PreviewSampleMember("Order", "Customer", "string", ["Ada", "Grace", "Ada"], false))]);
        var member = Assert.Single(_panel.Members);
        Assert.Equal("Ada | Grace", member.Text);
        // Leaving the box unchanged writes nothing.
        await member.CommitCommand.ExecuteAsync(null);
        Assert.Equal(0, _host.Changes);
        Assert.False(_panel.OpenFileCommand.CanExecute(null));

        member.Text = "Barbara |  | Linus, Jr.";
        await member.CommitCommand.ExecuteAsync(null);
        Assert.Equal(1, _host.Changes);
        Assert.Equal("Order.Customer now shows your values.", _host.Status);
        await _panel.LoadAsync(default);
        var kept = Assert.Single(_panel.Settings!.Values!);
        Assert.Equal(("Order.Customer", "Barbara/Linus, Jr."), (kept.Member, string.Join('/', kept.Values)));
        _panel.OpenFileCommand.Execute(null);
        Assert.Equal(Path.Combine(_directory, PreviewSampleCatalog.FileName), _host.Opened);

        member.Text = "";
        await member.CommitCommand.ExecuteAsync(null);
        await _panel.LoadAsync(default);
        Assert.Null(_panel.Settings);
    }

    [Fact]
    public async Task TheValuesShownCanBeKeptAsAStartAndARenderOfTheSameDataLeavesTheBoxesAlone()
    {
        Assert.False(_panel.KeepValuesCommand.CanExecute(null));
        PreviewDesignData Render() => Data(new("Order", "Customer", "string", ["Ada"], false), new("Order", "Total", "decimal", ["19.5", "240"], false));
        _panel.Show([Render()]);
        var first = _panel.Members[0];
        _panel.Show([Render()]);
        Assert.Same(first, _panel.Members[0]);
        await _panel.KeepValuesCommand.ExecuteAsync(null);
        Assert.Equal(["Order.Customer", "Order.Total"], (await PreviewSampleCatalog.LoadAsync(_directory)).Values.Select(value => value.Member));
    }

    [Fact]
    public async Task ValuesTheProjectKeepsAreAllShownAndNotReplacedByWhatThePreviewUsed()
    {
        string[] own = ["Ada", "Barbara", "Edsger", "Frances", "Grace", "Linus", "Ada"];
        await PreviewSampleCatalog.SaveAsync(_directory, [new("Customer", own)]);
        await _panel.LoadAsync(default);
        // The preview reports the first few it used, or in another state none of them.
        _panel.Show([Data(new("Order", "Customer", "string", ["Ada", "Barbara", "Edsger", "Frances", "Grace"], true), new("Order", "Note", "string", ["Rush"], false))]);
        Assert.Equal(string.Join(" | ", own), _panel.Members[0].Text);

        await _panel.KeepValuesCommand.ExecuteAsync(null);
        var kept = (await PreviewSampleCatalog.LoadAsync(_directory)).Values;
        Assert.Equal(["Customer", "Order.Note"], kept.Select(value => value.Member));
        Assert.Equal(own, kept[0].Values);

        _panel.Members[0].Text += " | Margaret";
        await _panel.Members[0].CommitCommand.ExecuteAsync(null);
        Assert.Equal([.. own, "Margaret"], (await PreviewSampleCatalog.LoadAsync(_directory)).Values.Single(value => value.Member == "Order.Customer").Values);
    }

    [Fact]
    public async Task AViewWithoutAProjectSaysThatItsValuesCannotBeKept()
    {
        _host.SampleProjectDirectory = null;
        _panel.Show([Data(new PreviewSampleMember("", "Title", "string", ["Ada"], false))]);
        _panel.Members[0].Text = "Mine";
        await _panel.Members[0].CommitCommand.ExecuteAsync(null);
        Assert.Contains("kept with a project", _host.Status, StringComparison.Ordinal);
        Assert.Equal(0, _host.Changes);
    }

    private static PreviewDesignData Data(params PreviewSampleMember[] members) => new("DataContext", PreviewDesignDataKinds.Sample, "Shop.Order", "", Members: members);

    private sealed class Host : ISampleDataHost
    {
        public int Changes { get; private set; }
        public string Status { get; private set; } = "";
        public string? Opened { get; private set; }
        public string? SampleViewPath => "C:/shop/OrderView.xaml";
        public string? SampleProjectDirectory { get; set; }
        public void SampleDataChanged() => Changes++;
        public void ReportStatus(string status) => Status = status;
        public void OpenFile(string path) => Opened = path;
        public Task AskAgentForSampleDataAsync(string viewPath) => Task.CompletedTask;
    }
}
