using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;
using WpfStudio.Core.Wpf.PreviewData;
using WpfStudio.Inspection.Protocol;

namespace WpfStudio.App.Features.Inspection;

/// <summary>
/// One value of the captured tree in the review. Unticking a row leaves it, and everything beneath it, out of the file. A
/// value that was not read (a cycle, a limit, a command) shows why and has no tick box.
/// </summary>
public sealed partial class LiveDataRow : ObservableObject, Behaviors.ITreeRow
{
    private readonly Action _changed;

    public LiveDataRow(string name, string path, LiveDataValue value, bool redacted, Action changed)
    {
        _changed = changed;
        Name = name;
        Path = path;
        Redacted = redacted;
        CanInclude = value.Kind != LiveDataKinds.Omitted;
        Value = value.Kind switch
        {
            LiveDataKinds.Null => "null",
            LiveDataKinds.Value => redacted ? "(left empty: looks secret)" : Quote(value),
            LiveDataKinds.Object => Simple(value.Type),
            LiveDataKinds.List => Simple(value.Type) + " · " + (value.Count is { } count && count > (value.Items?.Count ?? 0)
                ? $"first {value.Items?.Count ?? 0} of {count.ToString("N0", CultureInfo.CurrentCulture)} items" : $"{value.Count ?? 0} items"),
            _ => value.Note ?? "Not read"
        };
    }

    public string Name { get; }
    /// <summary>The path the writer knows the value by: <c>Customer.Name</c>, <c>Orders[2]</c>.</summary>
    public string Path { get; }
    public string Value { get; }
    public bool Redacted { get; }
    public bool CanInclude { get; }
    public ObservableCollection<LiveDataRow> Children { get; } = [];
    System.Collections.IEnumerable Behaviors.ITreeRow.ChildRows => Children;

    [ObservableProperty]
    public partial bool IsIncluded { get; set; } = true;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    partial void OnIsIncludedChanged(bool value) => _changed();

    private static string Quote(LiveDataValue value) => value.IsEnum || value.Type is "System.Boolean" or "System.Int32" or "System.Int64" or "System.Double" or "System.Decimal"
        ? value.Text ?? "" : "\"" + (value.Text is { Length: > 120 } text ? text[..120] + "…" : value.Text) + "\"";

    private static string Simple(string? type) => type is null ? "" : type.Contains('<', StringComparison.Ordinal) ? type : type[(type.LastIndexOf('.') + 1)..];
}

/// <summary>
/// The review of captured data before it becomes a view's preview data: which values to keep, which were left empty as
/// secrets, which view declares it and where the file goes. Save writes the file through the change review; capturing
/// again for the same view writes the same file.
/// </summary>
public sealed partial class LiveDataCaptureViewModel : ObservableObject
{
    private ILiveDataCaptureHost? _host;
    private LiveDataCaptureResult? _capture;
    private LiveDataWriteResult? _file;
    private string? _savedView;
    private CancellationTokenSource? _saving;

    public ObservableCollection<LiveDataRow> Rows { get; } = [];
    public ObservableCollection<string> RedactedNames { get; } = [];
    public ObservableCollection<string> Notes { get; } = [];
    public ObservableCollection<LiveDataCaptureTarget> Views { get; } = [];

    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial LiveDataCaptureTarget? SelectedView { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    public partial string DataPath { get; set; } = "";

    [ObservableProperty]
    public partial string FileDescription { get; set; } = "";

    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(OpenInDesignerCommand))]
    public partial bool IsSaving { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenInDesignerCommand))]
    public partial bool CanOpenInDesigner { get; set; }

    public bool HasRedactedNames => RedactedNames.Count > 0;
    public bool HasViews => Views.Count > 0;

    /// <summary>Shows a capture for review. <paramref name="problem"/> says why no view can declare it, when none can; the data can still be looked at.</summary>
    public void Open(LiveDataCaptureResult capture, IReadOnlyList<LiveDataCaptureTarget> targets, string? problem, ILiveDataCaptureHost host)
    {
        _saving?.Cancel();
        _host = host;
        _capture = capture;
        _savedView = null;
        CanOpenInDesigner = false;
        var root = capture.Root ?? LiveDataValue.NullValue;
        var redacted = (capture.Redacted ?? []).ToHashSet(StringComparer.Ordinal);
        Rows.Clear();
        foreach (var row in Children(root, "", redacted)) Rows.Add(row);
        foreach (var row in Rows) row.IsExpanded = Rows.Count <= 12;
        RedactedNames.Clear();
        foreach (string name in redacted.Order(StringComparer.Ordinal)) RedactedNames.Add(name);
        Views.Clear();
        foreach (var target in targets) Views.Add(target);
        OnPropertyChanged(nameof(HasRedactedNames));
        OnPropertyChanged(nameof(HasViews));
        Title = "Capture as preview data · " + (root.Type is { } type ? type[(type.LastIndexOf('.') + 1)..] : "no data");
        Summary = (root.Kind == LiveDataKinds.Object ? $"{root.Type} with {root.Members?.Count ?? 0} properties, read from the running application." : "")
            + (capture.Truncated ? " Some values were not read because a depth, item, size or time limit was reached; they are marked below." : "")
            + " Untick what the preview should not show.";
        SelectedView = Views.FirstOrDefault();
        Status = problem ?? "";
        Recompose();
        IsOpen = true;
    }

    partial void OnSelectedViewChanged(LiveDataCaptureTarget? value)
    {
        DataPath = value is null ? "" : LiveDataFileLocation.ProjectRelative(value.ProjectDirectory, value.DefaultDataPath);
        Recompose();
    }

    partial void OnDataPathChanged(string value) => DescribeFile();

    /// <summary>Writes the file again from the ticked rows, so the description and the notes match what Save would write.</summary>
    private void Recompose()
    {
        if (_capture?.Root is not { } root)
        {
            _file = null;
            DescribeFile();
            return;
        }
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        void Collect(IEnumerable<LiveDataRow> rows)
        {
            foreach (var row in rows)
            {
                if (!row.IsIncluded && row.CanInclude)
                {
                    excluded.Add(row.Path);
                    continue;
                }
                Collect(row.Children);
            }
        }
        Collect(Rows);
        _file = LiveDataSnapshotWriter.Write(new(root, SelectedView?.ProjectAssembly, excluded));
        Notes.Clear();
        foreach (string note in _file.Notes.Take(40)) Notes.Add(note);
        DescribeFile();
        SaveCommand.NotifyCanExecuteChanged();
    }

    private void DescribeFile()
    {
        if (_file is null || !_file.Success)
        {
            FileDescription = _file?.Error ?? "";
            return;
        }
        string kind = _file.Creatable
            ? "Plain design data: the designer builds each object with its constructor and sets its properties."
            : "Read without constructors (d:IsDesignTimeCreatable=\"False\"): the designer puts each value in the field behind its property. The notes say why.";
        string? where = SelectedView is { } view && LiveDataFileLocation.FromProjectRelative(view.ProjectDirectory, view.ViewPath, DataPath) is { Path: { } path }
            ? File(view, path) : null;
        FileDescription = kind + (where is null ? "" : " " + where);
    }

    private static string File(LiveDataCaptureTarget view, string path)
    {
        bool same = view.ExistingSource is not null && LiveDataFileLocation.Resolve(view.ViewPath, view.ProjectDirectory, view.ExistingSource) is { } existing
            && string.Equals(existing, path, StringComparison.OrdinalIgnoreCase);
        return same ? $"{System.IO.Path.GetFileName(view.ViewPath)} already reads this file; it is updated."
            : $"{System.IO.Path.GetFileName(view.ViewPath)} will declare it as d:DataContext" + (view.ExistingSource is null ? "." : $", in place of {view.ExistingSource}.");
    }

    private bool CanSave() => !IsSaving && _host is not null && SelectedView is not null && _file is { Success: true } && !string.IsNullOrWhiteSpace(DataPath);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        if (!CanSave()) return;
        var view = SelectedView!;
        var (path, error) = LiveDataFileLocation.FromProjectRelative(view.ProjectDirectory, view.ViewPath, DataPath);
        if (path is null)
        {
            Status = error!;
            return;
        }
        var file = _file!;
        var capture = _capture;
        var saving = _saving = new CancellationTokenSource();
        IsSaving = true;
        Status = "Preparing the change for review…";
        try
        {
            var outcome = await _host!.SaveLiveDataAsync(view, path, file, saving.Token);
            if (!ReferenceEquals(capture, _capture) || saving.IsCancellationRequested) return;
            Status = outcome.Status;
            if (outcome.Applied)
            {
                _savedView = view.ViewPath;
                CanOpenInDesigner = true;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (ReferenceEquals(capture, _capture)) Status = "The data was not saved: " + exception.Message;
        }
        finally
        {
            if (ReferenceEquals(saving, _saving))
            {
                IsSaving = false;
                _saving = null;
            }
            saving.Dispose();
        }
    }

    private bool CanOpen() => CanOpenInDesigner && !IsSaving && _savedView is not null && _host is not null;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private async Task OpenInDesignerAsync()
    {
        if (!CanOpen()) return;
        try
        {
            string? problem = await _host!.OpenLiveDataInDesignerAsync(_savedView!);
            if (problem is not null) Status = problem;
            else IsOpen = false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Status = exception.Message;
        }
    }

    [RelayCommand]
    private void Close()
    {
        _saving?.Cancel();
        IsOpen = false;
    }

    private IEnumerable<LiveDataRow> Children(LiveDataValue value, string path, HashSet<string> redacted)
    {
        if (value.Kind == LiveDataKinds.Object)
            foreach (var member in value.Members ?? [])
            {
                string memberPath = path.Length == 0 ? member.Name : path + "." + member.Name;
                yield return Row(member.Name, memberPath, member.Value, member.Redacted || redacted.Contains(memberPath), redacted);
            }
        else if (value.Kind == LiveDataKinds.List)
            for (int index = 0; index < (value.Items?.Count ?? 0); index++)
            {
                string itemPath = path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]";
                yield return Row("[" + index.ToString(CultureInfo.InvariantCulture) + "]", itemPath, value.Items![index], false, redacted);
            }
    }

    private LiveDataRow Row(string name, string path, LiveDataValue value, bool secret, HashSet<string> redacted)
    {
        var row = new LiveDataRow(name, path, value, secret, Recompose);
        foreach (var child in Children(value, path, redacted)) row.Children.Add(child);
        return row;
    }
}
