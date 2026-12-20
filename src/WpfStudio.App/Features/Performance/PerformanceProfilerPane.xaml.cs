using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using WpfStudio.App.Features.Profiling.Visuals;
using WpfStudio.Contracts.Profiling;

namespace WpfStudio.App.Features.Performance;

/// <summary>
/// Hosts the recording toolbar, the thread timeline, the six views of a trace and the method inspector. All state lives
/// in <see cref="PerformanceProfilerViewModel"/>; only the inspector's column is handled here, because it remembers the
/// width the reader dragged it to.
/// </summary>
public partial class PerformanceProfilerPane : UserControl
{
    /// <summary>The legend above the timeline, in the colours the lanes are drawn in.</summary>
    public static IReadOnlyList<BarSegment> StateLegend { get; } =
    [
        .. new[] { TraceThreadState.Running, TraceThreadState.Native, TraceThreadState.Lock, TraceThreadState.BlockedOnTask, TraceThreadState.Io, TraceThreadState.Sleep, TraceThreadState.Waiting }
            .Select(state => new BarSegment(TraceFormat.State(state), 0, TraceColors.StateIndex(state), "")),
    ];

    private PerformanceProfilerViewModel? _model;
    private GridLength _inspectorWidth = new(340);

    public PerformanceProfilerPane()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => Attach(e.NewValue as PerformanceProfilerViewModel);
        Loaded += (_, _) => Attach(DataContext as PerformanceProfilerViewModel);
        Unloaded += (_, _) => Attach(null);
        SizeChanged += (_, e) =>
        {
            // In a narrow docked layout the views stay usable: the inspector takes at most 45% of the width.
            if (InspectorColumn.Width.IsAbsolute && InspectorColumn.Width.Value > e.NewSize.Width * 0.45 && e.NewSize.Width > 0)
                InspectorColumn.Width = new GridLength(Math.Max(240, e.NewSize.Width * 0.45));
        };
    }

    private void Attach(PerformanceProfilerViewModel? model)
    {
        if (ReferenceEquals(model, _model)) return;
        if (_model is not null) _model.PropertyChanged -= ModelChanged;
        _model = model;
        if (_model is not null) _model.PropertyChanged += ModelChanged;
        UpdateInspectorColumn();
    }

    private void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PerformanceProfilerViewModel.IsInspectorVisible)) return;
        if (Dispatcher.CheckAccess()) UpdateInspectorColumn(); else _ = Dispatcher.BeginInvoke(UpdateInspectorColumn);
    }

    private void UpdateInspectorColumn()
    {
        if (_model is null) return;
        bool show = _model.IsInspectorVisible;
        if (show && InspectorColumn.Width.Value == 0) InspectorColumn.Width = _inspectorWidth;
        else if (!show && InspectorColumn.Width.Value > 0)
        {
            _inspectorWidth = InspectorColumn.Width;
            InspectorColumn.Width = new GridLength(0);
        }
    }

    // A choice made in a toolbar drop-down closes it.
    private void CloseMenus(object sender, RoutedEventArgs e)
    {
        LaunchButton.IsChecked = false;
        ExportButton.IsChecked = false;
    }
}
