using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Xaml;

namespace WpfStudio.App.Features.GridEditor;

/// <summary>A choice of the Size dropdown. "As written" is offered only to a row whose size the file sets with something else, such as a resource.</summary>
public sealed record GridEditorSizeOption(GridEditorSizeKind Kind, string Label)
{
    public static GridEditorSizeOption Auto { get; } = new(GridEditorSizeKind.Auto, "Auto");
    public static GridEditorSizeOption Star { get; } = new(GridEditorSizeKind.Star, "Star (*)");
    public static GridEditorSizeOption Pixels { get; } = new(GridEditorSizeKind.Pixel, "Pixels");
    public static GridEditorSizeOption AsWritten { get; } = new(GridEditorSizeKind.AsWritten, "As written");

    public static GridEditorSizeOption For(GridEditorSizeKind kind) => kind switch
    {
        GridEditorSizeKind.Auto => Auto,
        GridEditorSizeKind.Star => Star,
        GridEditorSizeKind.Pixel => Pixels,
        _ => AsWritten,
    };

    public override string ToString() => Label;
}

/// <summary>
/// One row or column of the form: its size as a kind and a number, its minimum and maximum (0 is not set), its shared size group and how many
/// children sit in it. A value left as it was read keeps the text the file had; a markup value is shown as written and kept.
/// </summary>
public sealed partial class GridEditorLineViewModel : ObservableObject
{
    private readonly GridEditorTableViewModel _table;
    private double _stars = 1, _pixels = 40;
    private readonly bool _ready;

    public GridEditorLineViewModel(GridEditorTableViewModel table, GridEditorDefinition? original, GridEditorSize? size = null)
    {
        _table = table;
        Original = original;
        var start = original?.Size ?? size ?? GridEditorSize.OneStar;
        SizeOptions = start.Kind == GridEditorSizeKind.AsWritten
            ? [GridEditorSizeOption.Auto, GridEditorSizeOption.Star, GridEditorSizeOption.Pixels, GridEditorSizeOption.AsWritten]
            : [GridEditorSizeOption.Auto, GridEditorSizeOption.Star, GridEditorSizeOption.Pixels];
        if (start.Kind == GridEditorSizeKind.Star) _stars = start.Value;
        if (start.Kind == GridEditorSizeKind.Pixel) _pixels = start.Value;
        _sizeOption = GridEditorSizeOption.For(start.Kind);
        MinWritten = Written(original?.Min);
        MaxWritten = Written(original?.Max);
        MinValue = Number(original?.Min) ?? 0;
        MaxValue = Number(original?.Max) ?? 0;
        Shared = original?.SharedSizeGroup ?? "";
        _ready = true;
    }

    /// <summary>The definition this line was read as; null for a line added here.</summary>
    public GridEditorDefinition? Original { get; }

    /// <summary>The form can move or delete this line but not change it: the file sets its size with element syntax.</summary>
    public bool IsLocked => Original?.Problem is not null;
    public string? LockReason => Original?.Problem;
    public bool CanChange => !IsLocked;

    /// <summary>Its index in the Grid as it will be: what Grid.Row or Grid.Column will say.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Origin), nameof(Description))]
    public partial int Position { get; set; }

    /// <summary>"new", "was 3", or nothing when it keeps its place.</summary>
    public string Origin => Original is null ? "new" : Original.Index != Position ? $"was {Original.Index}" : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChildCountText), nameof(Description))]
    public partial int ChildCount { get; set; }

    public string ChildCountText => ChildCount switch { 0 => "empty", 1 => "1 child", _ => $"{ChildCount} children" };

    // ------------------------------------------------------------ Size

    public IReadOnlyList<GridEditorSizeOption> SizeOptions { get; }

    public GridEditorSizeOption SizeOption
    {
        get => _sizeOption;
        set
        {
            if (value is null || value == _sizeOption || IsLocked) return;
            _sizeOption = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SizeValue));
            OnPropertyChanged(nameof(IsSizeValueEnabled));
            OnPropertyChanged(nameof(IsWrittenSize));
            Changed();
        }
    }

    private GridEditorSizeOption _sizeOption;

    /// <summary>The star weight or the pixels, as the size kind says; Auto has no number.</summary>
    public double SizeValue
    {
        get => _sizeOption.Kind == GridEditorSizeKind.Pixel ? _pixels : _stars;
        set
        {
            if (!double.IsFinite(value) || IsLocked) return;
            switch (_sizeOption.Kind)
            {
                case GridEditorSizeKind.Pixel when value != _pixels:
                    _pixels = value;
                    break;
                case GridEditorSizeKind.Star when value != _stars:
                    _stars = value;
                    break;
                default:
                    return;
            }
            OnPropertyChanged();
            Changed();
        }
    }

    public bool IsSizeValueEnabled => !IsLocked && _sizeOption.Kind is GridEditorSizeKind.Star or GridEditorSizeKind.Pixel;
    /// <summary>The size is kept as the file writes it (a resource, a unit): shown as text instead of a number.</summary>
    public bool IsWrittenSize => _sizeOption.Kind == GridEditorSizeKind.AsWritten;
    public string WrittenSize => Original?.Size.Written ?? "";

    /// <summary>The size to write: the one read when the kind and number are unchanged (so its text stays), else the new one.</summary>
    public GridEditorSize Size => _sizeOption.Kind switch
    {
        GridEditorSizeKind.Auto => GridEditorSize.Auto,
        GridEditorSizeKind.Star => Same(GridEditorSizeKind.Star, _stars) ?? GridEditorSize.Stars(_stars),
        GridEditorSizeKind.Pixel => Same(GridEditorSizeKind.Pixel, _pixels) ?? GridEditorSize.Pixels(_pixels),
        _ => Original?.Size ?? GridEditorSize.OneStar,
    };

    private GridEditorSize? Same(GridEditorSizeKind kind, double value)
        => Original?.Size is { } size && size.Kind == kind && Close(size.Value, value) ? size : null;

    // ------------------------------------------------------------ Minimum, maximum, group

    /// <summary>The minimum in pixels; 0 writes none.</summary>
    [ObservableProperty]
    public partial double MinValue { get; set; }

    partial void OnMinValueChanged(double value) => Changed();

    /// <summary>The maximum in pixels; 0 writes none.</summary>
    [ObservableProperty]
    public partial double MaxValue { get; set; }

    partial void OnMaxValueChanged(double value) => Changed();
    /// <summary>A minimum or maximum the file sets with markup or a unit: kept as written, so the number box is not shown.</summary>
    public string? MinWritten { get; }
    public string? MaxWritten { get; }
    public bool HasMinWritten => MinWritten is not null;
    public bool HasMaxWritten => MaxWritten is not null;

    /// <summary>The shared size group, typed or chosen from the groups the file already uses; empty writes none.</summary>
    [ObservableProperty]
    public partial string Shared { get; set; } = "";

    partial void OnSharedChanged(string value) => Changed();
    public IReadOnlyList<string> Groups => _table.Groups;

    public string? Min => Value(Original?.Min, MinWritten, MinValue);
    public string? Max => Value(Original?.Max, MaxWritten, MaxValue);

    public string? SharedSizeGroup
    {
        get
        {
            var group = (Shared ?? "").Trim();
            if (group == (Original?.SharedSizeGroup ?? "").Trim()) return Original?.SharedSizeGroup;
            return group.Length == 0 ? null : group;
        }
    }

    /// <summary>For screen readers and the tool tip: "Row 2: Auto, 3 children".</summary>
    public string Description => $"{_table.Noun} {Position}: {Size.Format()}, {ChildCountText}";

    /// <summary>What the planner is given for this line. A locked line is passed on exactly as read.</summary>
    public GridEditorLine ToLine() => IsLocked && Original is { } original
        ? GridEditorLine.From(original)
        : new(Original?.Index, Size, Min, Max, SharedSizeGroup);

    private void Changed()
    {
        if (!_ready) return;
        OnPropertyChanged(nameof(Description));
        _table.LineChanged();
    }

    private static string? Value(string? original, string? written, double value)
    {
        if (written is not null) return original;
        if (original is not null && Number(original) is { } before && Close(before, value)) return original;
        return value > 0 ? GridEditorSize.Number(value) : null;
    }

    /// <summary>Equal as the number boxes show them, rounded to two decimals.</summary>
    private static bool Close(double a, double b) => Math.Abs(a - b) <= 0.005;

    private static double? Number(string? text)
        => text is not null && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value >= 0 ? value : null;

    private static string? Written(string? text) => text is not null && Number(text) is null ? text : null;
}
