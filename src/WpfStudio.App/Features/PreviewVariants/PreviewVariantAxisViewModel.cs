using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Wpf.PreviewVariants;

namespace WpfStudio.App.Features.PreviewVariants;

/// <summary>A dimension the grid can go across or down by, as the dropdowns name it.</summary>
public sealed record PreviewVariantSide(PreviewVariantDimension Value, string Label);

/// <summary>One value of a varying dimension, with the tick that puts it in the grid.</summary>
public sealed partial class PreviewVariantOptionViewModel(PreviewVariantValue value, bool isTicked, Action changed) : ObservableObject
{
    public PreviewVariantValue Value { get; } = value;
    public string Label => Value.Label;

    [ObservableProperty]
    public partial bool IsTicked { get; set; } = isTicked;

    partial void OnIsTickedChanged(bool value) => changed();
}

/// <summary>
/// One dimension in the form: ticks for its values while it varies across or down, otherwise the one value every tile
/// keeps. Both are kept, so moving a dimension in and out of the grid loses neither.
/// </summary>
public sealed partial class PreviewVariantAxisViewModel : ObservableObject
{
    private readonly Action _changed;

    public PreviewVariantAxisViewModel(PreviewVariantDimension dimension, PreviewVariantCatalog catalog, PreviewVariantAxis axis, bool isVarying, Action changed)
    {
        _changed = changed;
        Dimension = dimension;
        Name = PreviewVariantsViewModel.NameOf(dimension);
        Values = catalog.ValuesOf(dimension);
        var ticked = new HashSet<string>(axis.Ticked, StringComparer.OrdinalIgnoreCase);
        Options = [.. Values.Select(value => new PreviewVariantOptionViewModel(value, ticked.Contains(value.Key), changed))];
        Fixed = catalog.Find(dimension, axis.Fixed) ?? Values.FirstOrDefault();
        IsVarying = isVarying;
    }

    public PreviewVariantDimension Dimension { get; }
    public string Name { get; }
    public IReadOnlyList<PreviewVariantValue> Values { get; }
    public IReadOnlyList<PreviewVariantOptionViewModel> Options { get; }

    [ObservableProperty]
    public partial PreviewVariantValue? Fixed { get; set; }

    [ObservableProperty]
    public partial bool IsVarying { get; set; }

    partial void OnFixedChanged(PreviewVariantValue? value) => _changed();

    public PreviewVariantAxis ToAxis() =>
        new(Dimension, Fixed?.Key ?? "", [.. Options.Where(option => option.IsTicked).Select(option => option.Value.Key)]);

    public bool Has(string key) => IsVarying ? Options.Any(option => option.IsTicked && option.Value.Key == key) : Fixed?.Key == key;
}
