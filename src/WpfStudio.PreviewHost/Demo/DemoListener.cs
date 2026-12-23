using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using WpfStudio.Contracts;

namespace WpfStudio.PreviewHost.Demo;

/// <summary>Writes down what a person does in the view as the steps that would do it again.</summary>
internal sealed class DemoListener : IDisposable
{
    private readonly DemoTargets _targets;
    private readonly Func<double> _now;
    private readonly FrameworkElement _root;
    private readonly List<(double Time, PreviewDemoStep Step)> _steps = [];

    public DemoListener(PreviewScene scene, DemoTargets targets, Func<double> now)
    {
        _targets = targets;
        _now = now;
        _root = scene.Viewport!;
        _root.AddHandler(ButtonBase.ClickEvent, (RoutedEventHandler)Clicked, handledEventsToo: true);
        _root.AddHandler(Selector.SelectionChangedEvent, (SelectionChangedEventHandler)Selected, handledEventsToo: true);
        _root.AddHandler(TextBoxBase.TextChangedEvent, (TextChangedEventHandler)Typed, handledEventsToo: true);
        _root.AddHandler(Expander.ExpandedEvent, (RoutedEventHandler)Expanded, handledEventsToo: true);
        _root.AddHandler(Expander.CollapsedEvent, (RoutedEventHandler)Collapsed, handledEventsToo: true);
        _root.AddHandler(RangeBase.ValueChangedEvent, (RoutedPropertyChangedEventHandler<double>)Moved, handledEventsToo: true);
    }

    /// <summary>The steps, each holding until the next one began.</summary>
    public IReadOnlyList<PreviewDemoStep> Steps(double end) =>
        [.. _steps.Select((entry, index) => entry.Step with { Hold = Math.Round(Math.Max(0.5, Math.Min(6, (index + 1 < _steps.Count ? _steps[index + 1].Time : end) - entry.Time)), 1) })];

    private void Add(FrameworkElement element, PreviewDemoAction action, string? value = null, string? property = null)
    {
        if (_steps.Count >= PreviewDemoRequest.MaximumSteps) return;
        var step = new PreviewDemoStep("", action, _targets.NameOf(element), property, value);
        // Typing a word or dragging a slider is one step, whatever number of changes it takes.
        if (_steps.Count > 0 && _steps[_steps.Count - 1] is var last && last.Step.Action == action && last.Step.Target == step.Target && action is PreviewDemoAction.Type or PreviewDemoAction.Set or PreviewDemoAction.Select)
            _steps[_steps.Count - 1] = (last.Time, step);
        else _steps.Add((_now(), step));
    }

    private void Clicked(object sender, RoutedEventArgs args)
    {
        if (args.OriginalSource is ButtonBase button && !DemoTargets.IsPart(button)) Add(button, PreviewDemoAction.Click);
    }

    private void Selected(object sender, SelectionChangedEventArgs args)
    {
        if (args.OriginalSource is Selector { SelectedIndex: >= 0 } selector && !DemoTargets.IsPart(selector)) Add(selector, PreviewDemoAction.Select, DemoTargets.ItemText(selector, selector.SelectedIndex));
    }

    private void Typed(object sender, TextChangedEventArgs args)
    {
        // Only what a person types is a step; text that a binding puts in the box changes it without the caret there.
        if (args.OriginalSource is TextBox { IsKeyboardFocused: true } box) Add(DemoTargets.IsPart(box) && box.TemplatedParent is FrameworkElement owner ? owner : box, PreviewDemoAction.Type, box.Text);
    }

    private void Expanded(object sender, RoutedEventArgs args)
    {
        if (args.OriginalSource is Expander expander) Add(expander, PreviewDemoAction.Expand);
    }

    private void Collapsed(object sender, RoutedEventArgs args)
    {
        if (args.OriginalSource is Expander expander) Add(expander, PreviewDemoAction.Collapse);
    }

    private void Moved(object sender, RoutedPropertyChangedEventArgs<double> args)
    {
        if (args.OriginalSource is Slider { IsMouseCaptureWithin: true } or Slider { IsKeyboardFocusWithin: true })
            Add((Slider)args.OriginalSource, PreviewDemoAction.Set, args.NewValue.ToString("0.##", CultureInfo.InvariantCulture), nameof(RangeBase.Value));
    }

    public void Dispose()
    {
        _root.RemoveHandler(ButtonBase.ClickEvent, (RoutedEventHandler)Clicked);
        _root.RemoveHandler(Selector.SelectionChangedEvent, (SelectionChangedEventHandler)Selected);
        _root.RemoveHandler(TextBoxBase.TextChangedEvent, (TextChangedEventHandler)Typed);
        _root.RemoveHandler(Expander.ExpandedEvent, (RoutedEventHandler)Expanded);
        _root.RemoveHandler(Expander.CollapsedEvent, (RoutedEventHandler)Collapsed);
        _root.RemoveHandler(RangeBase.ValueChangedEvent, (RoutedPropertyChangedEventHandler<double>)Moved);
    }
}
