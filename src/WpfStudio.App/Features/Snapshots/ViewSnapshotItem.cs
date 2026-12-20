using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Imaging.SnapshotCompare;

namespace WpfStudio.App.Features.Snapshots;

/// <summary>One row of the results list: a view in a scenario and what its comparison found.</summary>
public sealed partial class ViewSnapshotItem(ViewSnapshotCheck check) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(StatusText), nameof(Message), nameof(CanApprove), nameof(Order))]
    public partial ViewSnapshotCheck Check { get; private set; } = check;

    public string Name => Path.GetFileNameWithoutExtension(Check.View);
    public string View => Check.View;
    public string Scenario => Check.Scenario;
    public string Folder => Check.Store.Folder;
    public SnapshotStatus Status => Check.Status;
    public string Message => Check.Outcome.Message;
    public bool CanApprove => Check.CanApprove;

    /// <summary>"Changed 2.41%", "Unchanged", "New", "Missing", "Failed".</summary>
    public string StatusText => Status switch
    {
        SnapshotStatus.Changed when Check.Outcome.Comparison is { Difference: SnapshotDifference.SizeChanged } => "Size changed",
        SnapshotStatus.Changed when Check.Outcome.Comparison is { } comparison => "Changed " + comparison.PercentText(CultureInfo.CurrentCulture),
        SnapshotStatus.Changed => "Changed",
        _ => Status.ToString(),
    };

    /// <summary>Changes first, then what needs attention, then what is fine; within that the list keeps view and scenario order.</summary>
    public int Order => Status switch
    {
        SnapshotStatus.Changed => 0,
        SnapshotStatus.Failed => 1,
        SnapshotStatus.Missing => 2,
        SnapshotStatus.New => 3,
        _ => 4,
    };

    /// <summary>Takes a newer result for the same view and scenario, after an approval or a second comparison.</summary>
    internal void Update(ViewSnapshotCheck check) => Check = check;
}
