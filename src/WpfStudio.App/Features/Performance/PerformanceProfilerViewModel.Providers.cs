using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Inputs;

namespace WpfStudio.App.Features.Performance;

/// <summary>A well-known event provider in the recording options: whether it is recorded, and from which level.</summary>
public sealed partial class EventProviderRow(EventProviderChoice choice, Action<EventProviderRow> changed) : ObservableObject
{
    private bool _syncing;
    public EventProviderChoice Choice { get; } = choice;
    public string Name => Choice.Name;
    public string Description => Choice.Description;

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    [ObservableProperty]
    public partial int Level { get; set; } = choice.Level;

    partial void OnIsCheckedChanged(bool value)
    {
        if (!_syncing) changed(this);
    }

    partial void OnLevelChanged(int value)
    {
        if (!_syncing && IsChecked) changed(this);
    }

    /// <summary>Shows what the text says about this provider, without writing it back.</summary>
    internal void Show(string? entry)
    {
        _syncing = true;
        try
        {
            IsChecked = entry is not null;
            Level = entry is null ? Choice.Level : EventProviderChoices.LevelOf(entry) ?? 5;
        }
        finally
        {
            _syncing = false;
        }
    }
}

/// <summary>
/// The "More providers" checklist. <see cref="ExtraProviders"/> stays the one form that is recorded and that can be typed;
/// each row shows whether its provider is in that text, and checking a row or choosing its level edits the text.
/// </summary>
public sealed partial class PerformanceProfilerViewModel
{
    private bool _writingProviders;

    public IReadOnlyList<EventProviderRow> ProviderChoices => field ??= [.. EventProviderChoices.WellKnown.Select(choice => new EventProviderRow(choice, ProviderRowChanged))];

    partial void OnExtraProvidersChanged(string value)
    {
        if (_writingProviders) return;
        foreach (var row in ProviderChoices) row.Show(EventProviderChoices.Find(value, row.Name));
    }

    private void ProviderRowChanged(EventProviderRow row)
    {
        string? existing = EventProviderChoices.Find(ExtraProviders, row.Name);
        // A typed entry keeps its own keywords and arguments when only its level is chosen here.
        string? entry = !row.IsChecked ? null : existing is not null ? EventProviderChoices.WithLevel(existing, row.Level) : EventProviderChoices.Entry(row.Choice, row.Level);
        _writingProviders = true;
        try
        {
            ExtraProviders = EventProviderChoices.Set(ExtraProviders, row.Name, entry);
        }
        finally
        {
            _writingProviders = false;
        }
    }
}
