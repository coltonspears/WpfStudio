using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.ChoiceInputs;
using WpfStudio.Core.Wpf.XamlPropertyGrid;

namespace WpfStudio.App.Features.XamlPropertyGrid;

/// <summary>A group's heading in the property list.</summary>
public sealed record XamlPropertyGridGroupHeader(string Name);

/// <summary>
/// One property of the element and its editor. Every editor writes through <see cref="XamlPropertyGridViewModel"/> the moment a value is
/// complete and valid; a value that is not valid is refused with <see cref="Error"/> and nothing is written.
/// </summary>
public sealed partial class XamlPropertyGridRowViewModel : ObservableObject
{
    public const string NotSet = "(not set)";
    private readonly XamlPropertyGridViewModel _owner;
    private bool _refreshing;

    public XamlPropertyGridRowViewModel(XamlPropertyGridViewModel owner, XamlPropertyGridRowInfo info, IReadOnlyList<string> resources)
    {
        _owner = owner;
        Name = info.Name;
        Group = info.Group;
        Spec = info.Editor;
        TypeName = info.TypeName;
        Choices = [NotSet, .. info.Editor.Choices];
        Resources = resources;
        Refresh(info);
    }

    public string Name { get; }
    public string Group { get; }
    /// <summary>The heading the row is listed under: "Set" when it was set as the element was read, else its group. A row does not move while the editor is open.</summary>
    public string Section { get; init; } = "";
    public XamlPropertyGridEditorSpec Spec { get; }
    public XamlPropertyGridEditorKind Kind => Spec.Kind;
    public string? TypeName { get; }
    public string ToolTip => TypeName is null ? Name : $"{Name} ({TypeName})";
    /// <summary>The dropdown of a choice: "(not set)" and then the values.</summary>
    public IReadOnlyList<string> Choices { get; }
    /// <summary>The brush or colour resources a Brush or Color row can refer to.</summary>
    public IReadOnlyList<string> Resources { get; }
    public bool HasResources => Resources.Count > 0;
    public bool IsBoundedInteger => Kind == XamlPropertyGridEditorKind.Integer && Spec.Minimum > int.MinValue && Spec.Maximum < int.MaxValue;
    public bool AllowsAuto => Spec.AllowsAuto;
    public double MinimumValue => Spec.Minimum;
    public double MaximumValue => Spec.Maximum;

    /// <summary>The attribute's decoded value; null when no attribute sets it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSet), nameof(IsMarkup), nameof(EditorTemplate), nameof(Swatch), nameof(ResourceText), nameof(FontChoices), nameof(FontNote))]
    [NotifyCanExecuteChangedFor(nameof(ResetCommand))]
    public partial string? Value { get; private set; }

    /// <summary>Where the property is set with element syntax or as content; such a row is read-only.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSet), nameof(EditorTemplate), nameof(IsInElement))]
    public partial int? ElementStart { get; private set; }

    [ObservableProperty]
    public partial string Error { get; set; } = "";

    public bool IsSet => Value is not null || ElementStart is not null;
    public bool IsInElement => ElementStart is not null;
    public bool IsMarkup => XamlPropertyGridValues.IsMarkup(Value) && !(IsBrushOrColor && Reference is not null);
    private bool IsBrushOrColor => Kind is XamlPropertyGridEditorKind.Brush or XamlPropertyGridEditorKind.Color;
    private XamlPropertyGridResourceReference? Reference => XamlPropertyGridValues.ResourceReference(Value);

    /// <summary>Which editor the row shows: a markup extension stays text until it is reset, and element syntax is not edited here.</summary>
    public string EditorTemplate => ElementStart is not null ? "Element" : IsMarkup ? "Markup" : Kind switch
    {
        XamlPropertyGridEditorKind.Choice => "Choice",
        XamlPropertyGridEditorKind.Boolean => "Boolean",
        XamlPropertyGridEditorKind.Number => "Number",
        XamlPropertyGridEditorKind.Integer => IsBoundedInteger ? "Bounded" : "Number",
        XamlPropertyGridEditorKind.Thickness or XamlPropertyGridEditorKind.CornerRadius => "Sides",
        XamlPropertyGridEditorKind.Brush or XamlPropertyGridEditorKind.Color => "Colour",
        XamlPropertyGridEditorKind.FontFamily => "Font",
        _ => "Text",
    };

    // ------------------------------------------------------------------ Text, markup and numbers

    /// <summary>The text the box shows; a change from the box (on Enter or when it loses focus) is checked and written.</summary>
    [ObservableProperty]
    public partial string EditText { get; set; } = "";

    partial void OnEditTextChanged(string value)
    {
        if (_refreshing) return;
        switch (Kind)
        {
            case XamlPropertyGridEditorKind.Number when !IsMarkup:
                if (value.Trim().Length == 0)
                {
                    Write(null);
                    return;
                }
                if (XamlPropertyGridValues.TryNumber(value, Spec.AllowsAuto, out var number, out var numberError)) Write(number); else Refuse(numberError!);
                return;
            case XamlPropertyGridEditorKind.Integer when !IsMarkup:
                if (value.Trim().Length == 0)
                {
                    Write(null);
                    return;
                }
                if (XamlPropertyGridValues.TryInteger(value, Spec.Minimum, Spec.Maximum, out var integer, out var integerError)) Write(integer); else Refuse(integerError!);
                return;
            case XamlPropertyGridEditorKind.Brush or XamlPropertyGridEditorKind.Color when !IsMarkup:
                if (value.Trim().Length == 0)
                {
                    Write(null);
                    return;
                }
                if (XamlPropertyGridValues.TryColor(value, out var colour, out var colourError)) Write(colour); else Refuse(colourError!);
                return;
            default:
                // A text box writes what was typed, an empty one included (Text="" is a value); Reset removes the attribute.
                Write(value);
                return;
        }
    }

    /// <summary>A bounded whole number such as Grid.Row, from the number box with spin buttons.</summary>
    [ObservableProperty]
    public partial double IntegerValue { get; set; }

    partial void OnIntegerValueChanged(double value)
    {
        if (_refreshing) return;
        Write(((int)Math.Round(value)).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [RelayCommand]
    private void UseAuto() => Write("Auto");

    // ------------------------------------------------------------------ Choices and check boxes

    [ObservableProperty]
    public partial string? SelectedChoice { get; set; }

    partial void OnSelectedChoiceChanged(string? value)
    {
        if (_refreshing || value is null) return;
        Write(value == NotSet ? null : value);
    }

    /// <summary>Three states: null is not set, then true and false.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CheckNotSet), nameof(CheckTrue), nameof(CheckFalse))]
    public partial bool? Check { get; set; }

    /// <summary>The three segments of a boolean row; choosing one sets <see cref="Check"/>, and the others clear themselves.</summary>
    public bool CheckNotSet
    {
        get => Check is null;
        set
        {
            if (value) Check = null;
        }
    }

    public bool CheckTrue
    {
        get => Check == true;
        set
        {
            if (value) Check = true;
        }
    }

    public bool CheckFalse
    {
        get => Check == false;
        set
        {
            if (value) Check = false;
        }
    }

    partial void OnCheckChanged(bool? value)
    {
        if (_refreshing) return;
        Write(value switch { true => "True", false => "False", null => null });
    }

    // ------------------------------------------------------------------ Thickness and corner radius

    /// <summary>One box for all sides, or four.</summary>
    [ObservableProperty]
    public partial bool FourSides { get; set; }

    [ObservableProperty]
    public partial string Side1 { get; set; } = "";

    [ObservableProperty]
    public partial string Side2 { get; set; } = "";

    [ObservableProperty]
    public partial string Side3 { get; set; } = "";

    [ObservableProperty]
    public partial string Side4 { get; set; } = "";

    public string SideLabels => Kind == XamlPropertyGridEditorKind.CornerRadius ? "Top left, top right, bottom right, bottom left" : "Left, top, right, bottom";
    partial void OnSide1Changed(string value) => WriteSides(fromUniform: !FourSides);
    partial void OnSide2Changed(string value) => WriteSides(false);
    partial void OnSide3Changed(string value) => WriteSides(false);
    partial void OnSide4Changed(string value) => WriteSides(false);

    partial void OnFourSidesChanged(bool value)
    {
        if (_refreshing) return;
        // Four boxes start from the one; back to one box, it shows the first side, which is written for all of them when it changes.
        _refreshing = true;
        try
        {
            if (!value) Side2 = Side3 = Side4 = Side1;
            else
            {
                if (Side2.Length == 0) Side2 = Side1;
                if (Side3.Length == 0) Side3 = Side1;
                if (Side4.Length == 0) Side4 = Side1;
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void WriteSides(bool fromUniform)
    {
        if (_refreshing) return;
        string[] sides = fromUniform ? [Side1, Side1, Side1, Side1] : [Side1, Side2, Side3, Side4];
        if (sides.All(side => side.Trim().Length == 0))
        {
            Write(null);
            return;
        }
        var numbers = new double[4];
        for (var i = 0; i < 4; i++)
            if (!XamlPropertyGridValues.TryNumber(sides[i], false, out var number, out _) || !double.TryParse(number, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out numbers[i]))
            {
                Refuse("Type a number for every side, such as 4 or 0.5.");
                return;
            }
        Write(Kind == XamlPropertyGridEditorKind.CornerRadius
            ? XamlPropertyGridValues.FormatCornerRadius(numbers[0], numbers[1], numbers[2], numbers[3])
            : XamlPropertyGridValues.FormatThickness(numbers[0], numbers[1], numbers[2], numbers[3]));
    }

    // ------------------------------------------------------------------ Brushes and colours

    /// <summary>The colour the value shows, for the swatch; null for a resource, a gradient or nothing.</summary>
    public Brush? Swatch
    {
        get
        {
            if (Value is null || XamlPropertyGridValues.IsMarkup(Value)) return null;
            try
            {
                return new BrushConverter().ConvertFromInvariantString(Value) is SolidColorBrush brush ? Frozen(brush) : null;
            }
            catch (Exception exception) when (exception is FormatException or NotSupportedException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    private static Brush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>The resource reference the value is, as written; empty for anything else.</summary>
    public string ResourceText => IsBrushOrColor ? Reference?.Markup ?? "" : "";

    [ObservableProperty]
    public partial string? SelectedResource { get; set; }

    partial void OnSelectedResourceChanged(string? value)
    {
        if (_refreshing || value is null) return;
        // A dynamic reference stays dynamic, so a theme that swaps the resource keeps working.
        Write(new XamlPropertyGridResourceReference(value, Reference?.IsDynamic == true).Markup);
    }

    // ------------------------------------------------------------------ Font family

    public Services.FontCatalog Fonts => _owner.Fonts;
    /// <summary>The installed families, with the family the attribute names first when they lack it, so the dropdown shows it chosen.</summary>
    public IReadOnlyList<string> FontChoices => ChoiceInputFonts.WithCurrent(Fonts.Families, Value);
    /// <summary>What is drawn here when the family the attribute names first is not installed; empty when it is, or for another kind of row.</summary>
    public string FontNote => Kind == XamlPropertyGridEditorKind.FontFamily && !IsMarkup ? ChoiceInputFonts.MissingNote(Value, Fonts.Names, "the default font") ?? "" : "";

    /// <summary>The installed families have been read: the list and the note follow them.</summary>
    internal void FontsChanged()
    {
        if (Kind != XamlPropertyGridEditorKind.FontFamily) return;
        OnPropertyChanged(nameof(FontChoices));
        OnPropertyChanged(nameof(FontNote));
    }

    /// <summary>A family picked from the dropdown; a typed name is written from <see cref="EditText"/> when the box loses focus.</summary>
    [ObservableProperty]
    public partial string? SelectedFont { get; set; }

    partial void OnSelectedFontChanged(string? value)
    {
        if (_refreshing || value is null) return;
        Write(value);
    }

    // ------------------------------------------------------------------ Commands

    [RelayCommand(CanExecute = nameof(CanReset))]
    private void Reset() => Write(null);

    private bool CanReset() => Value is not null;

    [RelayCommand]
    private void GoToElement()
    {
        if (ElementStart is { } start) _owner.GoToElement(start);
    }

    private void Write(string? value)
    {
        Error = "";
        if (value == Value)
        {
            Refresh(Value, ElementStart);
            return;
        }
        if (!_owner.Write(this, value)) Refresh(Value, ElementStart);
    }

    private void Refuse(string error) => Error = error;

    internal void Refresh(XamlPropertyGridRowInfo info) => Refresh(info.Value, info.ElementStart);

    /// <summary>Shows the value the document has now, leaving a row whose value did not change (and what is being typed in it) alone.</summary>
    internal void Update(XamlPropertyGridRowInfo info)
    {
        if (info.Value != Value || info.ElementStart != ElementStart) Refresh(info);
    }

    /// <summary>Shows <paramref name="value"/> in every editor without writing it back.</summary>
    internal void Refresh(string? value, int? elementStart)
    {
        _refreshing = true;
        try
        {
            Value = value;
            ElementStart = elementStart;
            EditText = value ?? "";
            SelectedChoice = value is null ? NotSet : Choices.FirstOrDefault(choice => choice.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? NotSet;
            Check = value?.Trim().ToLowerInvariant() switch { "true" => true, "false" => false, _ => null };
            if (IsBoundedInteger)
                IntegerValue = int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var integer)
                    ? Math.Clamp(integer, Spec.Minimum, Spec.Maximum) : Spec.Minimum;
            SelectedFont = Kind == XamlPropertyGridEditorKind.FontFamily ? value : null;
            SelectedResource = Reference?.Key is { } key && Resources.Contains(key) ? key : null;
            var sides = Kind switch
            {
                XamlPropertyGridEditorKind.Thickness => XamlPropertyGridValues.ParseThickness(value),
                XamlPropertyGridEditorKind.CornerRadius => XamlPropertyGridValues.ParseCornerRadius(value),
                _ => null,
            };
            if (sides is not null)
            {
                FourSides = sides.Distinct().Count() > 1;
                Side1 = XamlPropertyGridValues.Format(sides[0]);
                Side2 = XamlPropertyGridValues.Format(sides[1]);
                Side3 = XamlPropertyGridValues.Format(sides[2]);
                Side4 = XamlPropertyGridValues.Format(sides[3]);
            }
            else if (value is null) Side1 = Side2 = Side3 = Side4 = "";
            if (Kind == XamlPropertyGridEditorKind.Brush || Kind == XamlPropertyGridEditorKind.Color)
                EditText = Reference is null ? value ?? "" : "";
        }
        finally
        {
            _refreshing = false;
        }
    }
}
