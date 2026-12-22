using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Resx;

namespace WpfStudio.App.Features.Resources;

/// <summary>A culture column of the table: the culture's name, how it is shown, and its file.</summary>
public sealed record ResxColumn(string Culture, string Header, string Path);

/// <summary>
/// One resource in the table. Setting a value or the comment asks the table to edit the file's text; the row shows the new
/// value at once and takes what the file says when the table reads it again.
/// </summary>
public sealed class ResxRowViewModel : ObservableObject
{
    private readonly ResxTableViewModel _owner;
    private ResxRow _row;
    private string _neutral = "";
    private string _comment = "";

    internal ResxRowViewModel(ResxTableViewModel owner, ResxRow row, IReadOnlyList<ResxColumn> columns)
    {
        _owner = owner;
        _row = row;
        Cells = columns.Select(column => new ResxCellViewModel(this, column.Culture)).ToArray();
        Update(row);
    }

    internal ResxRow Row => _row;
    public string Name => _row.Name;
    public int Order => _row.Order;
    public bool IsString => _row.IsString;
    /// <summary>True for a name only culture files have: the neutral file, which every culture falls back to, has no value.</summary>
    public bool IsNeutralMissing => _row.Neutral is null;
    public bool IsMissingTranslation => _row.IsMissingTranslation;
    public bool IsMultiLine => _row.IsMultiLine;
    /// <summary>The cells of the culture columns, in column order.</summary>
    public IReadOnlyList<ResxCellViewModel> Cells { get; }
    /// <summary>A resource that is not a string, described with its type; the table shows it read-only.</summary>
    public string TypeLabel => _row.Neutral is { IsString: false } entry ? entry.Description : "";

    public string NeutralValue
    {
        get => IsString ? _neutral : TypeLabel;
        set
        {
            if (!IsString || _neutral == value) return;
            _neutral = value;
            OnPropertyChanged();
            _owner.RequestValue(this, "", value);
        }
    }

    public string Comment
    {
        get => _comment;
        set
        {
            if (_comment == value) return;
            _comment = value;
            OnPropertyChanged();
            _owner.RequestComment(this, value);
        }
    }

    /// <summary>Takes the file's text, read again, without asking for an edit.</summary>
    internal void Update(ResxRow row)
    {
        bool shapeChanged = _row.IsString != row.IsString || _row.Neutral?.Type != row.Neutral?.Type || (_row.Neutral is null) != (row.Neutral is null);
        _row = row;
        if (_neutral != row.NeutralValue)
        {
            _neutral = row.NeutralValue;
            OnPropertyChanged(nameof(NeutralValue));
        }
        if (_comment != row.Comment)
        {
            _comment = row.Comment;
            OnPropertyChanged(nameof(Comment));
        }
        foreach (var cell in Cells) cell.Update(row.Translations.GetValueOrDefault(cell.Culture));
        OnPropertyChanged(nameof(IsMissingTranslation));
        OnPropertyChanged(nameof(IsMultiLine));
        if (shapeChanged)
        {
            OnPropertyChanged(nameof(IsString));
            OnPropertyChanged(nameof(TypeLabel));
            OnPropertyChanged(nameof(IsNeutralMissing));
            OnPropertyChanged(nameof(NeutralValue));
            foreach (var cell in Cells) cell.ShapeChanged();
        }
    }

    /// <summary>Shows the values last read from the files again, after an edit was refused.</summary>
    internal void Revert() => Update(_row);

    internal void RequestCell(ResxCellViewModel cell, string value) => _owner.RequestValue(this, cell.Culture, value);
}

/// <summary>A culture's value of one resource. Empty means the culture file has no entry and shows the neutral text.</summary>
public sealed class ResxCellViewModel(ResxRowViewModel row, string culture) : ObservableObject
{
    private string? _value;
    public string Culture { get; } = culture;

    public string Value
    {
        get => _value ?? "";
        set
        {
            if ((_value ?? "") == value) return;
            _value = value.Length == 0 ? null : value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsMissing));
            row.RequestCell(this, value);
        }
    }

    /// <summary>True for a string this culture has no value for.</summary>
    public bool IsMissing => string.IsNullOrEmpty(_value) && row.IsString;

    internal void Update(string? value)
    {
        if (_value == value) return;
        _value = value;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(IsMissing));
    }

    internal void ShapeChanged() => OnPropertyChanged(nameof(IsMissing));
}
