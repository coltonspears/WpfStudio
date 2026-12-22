using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Text.XamlColours;

namespace WpfStudio.App.Features.XamlColours;

/// <summary>
/// The colour picker's state: one colour seen as hue, saturation and value (for the square and the bars), as bytes (for the number
/// boxes) and as hex (for the text box), kept in step whichever is changed. Hex that does not parse never changes the colour. The
/// picker writes nothing itself: <see cref="Replacement"/> is what the editor puts in place of the original when the picker is accepted.
/// </summary>
public sealed partial class XamlColourPickerModel : ObservableObject
{
    private XamlColourHsv _hsv;
    private bool _updating;
    private IReadOnlyDictionary<XamlColour, IReadOnlyList<string>> _keysByColour = new Dictionary<XamlColour, IReadOnlyList<string>>();

    public XamlColourPickerModel(XamlColourToken token)
    {
        Token = token;
        Original = token.Literal ?? throw new ArgumentException("Only a literal colour can be picked.", nameof(token));
        _hsv = XamlColourHsv.From(Original.Colour);
        Show(null);
    }

    public XamlColourToken Token { get; }
    public XamlColourLiteral Original { get; }
    public XamlColour Colour => _hsv.ToColour();
    public bool IsChanged => Colour != Original.Colour || UseResource && SelectedKey is not null;

    public double Hue => _hsv.Hue;
    public double Saturation => _hsv.Saturation;
    public double Value => _hsv.Value;

    [ObservableProperty]
    public partial double Red { get; set; }

    [ObservableProperty]
    public partial double Green { get; set; }

    [ObservableProperty]
    public partial double Blue { get; set; }

    [ObservableProperty]
    public partial double Alpha { get; set; }

    [ObservableProperty]
    public partial string Hex { get; set; } = "";

    /// <summary>False while the hex box holds text that is not a colour; the colour stays what it was.</summary>
    [ObservableProperty]
    public partial bool HexIsValid { get; set; } = true;

    /// <summary>The colours of the project, most used first, once they have been read.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<XamlColourUse> ProjectColours { get; set; } = [];

    /// <summary>Resources of the kind the property takes whose colour is the picked one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUseResource))]
    public partial IReadOnlyList<string> MatchingKeys { get; set; } = [];

    [ObservableProperty]
    public partial bool UseResource { get; set; }

    [ObservableProperty]
    public partial string? SelectedKey { get; set; }

    /// <summary>A markup extension can replace an attribute's value, not an element's text.</summary>
    public bool CanUseResource => Token.IsAttribute && MatchingKeys.Count > 0;

    /// <summary>The project's resources by colour, for the kind of property being edited. Read off the UI thread when the picker opens.</summary>
    public void SetResources(IReadOnlyDictionary<XamlColour, IReadOnlyList<string>> keysByColour, IReadOnlyList<XamlColourUse> projectColours)
    {
        _keysByColour = keysByColour;
        ProjectColours = projectColours;
        UpdateKeys();
    }

    /// <summary>From the square: saturation and value, keeping the hue.</summary>
    public void SetSaturationValue(double saturation, double value) => Set(_hsv with { Saturation = Math.Clamp(saturation, 0, 1), Value = Math.Clamp(value, 0, 1) }, null);
    public void SetHue(double hue) => Set(_hsv with { Hue = Math.Clamp(hue, 0, 359.999) }, null);
    public void SetAlpha(byte alpha) => Set(_hsv with { Alpha = alpha }, null);

    /// <summary>A colour chosen whole, as from the row of project colours.</summary>
    public void SetColour(XamlColour colour) => Set(FromColour(colour), null);

    partial void OnRedChanged(double value) => FromBytes(nameof(Red));
    partial void OnGreenChanged(double value) => FromBytes(nameof(Green));
    partial void OnBlueChanged(double value) => FromBytes(nameof(Blue));
    partial void OnAlphaChanged(double value) => FromBytes(nameof(Alpha));

    partial void OnHexChanged(string value)
    {
        if (_updating) return;
        HexIsValid = XamlColourFormat.TryParse(value, out var literal);
        if (HexIsValid) Set(FromColour(literal.Colour), nameof(Hex));
    }

    partial void OnSelectedKeyChanged(string? value)
    {
        if (value is null) UseResource = false;
    }

    private void FromBytes(string source)
    {
        if (_updating) return;
        static byte Byte(double value) => (byte)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), 0, 255);
        Set(FromColour(new XamlColour(Byte(Alpha), Byte(Red), Byte(Green), Byte(Blue))), source);
    }

    // Grey has no hue and black no saturation: keep the ones shown, so dragging through them does not jump.
    private XamlColourHsv FromColour(XamlColour colour)
    {
        var hsv = XamlColourHsv.From(colour);
        if (hsv.Value == 0) return hsv with { Hue = _hsv.Hue, Saturation = _hsv.Saturation };
        if (hsv.Saturation == 0) return hsv with { Hue = _hsv.Hue };
        return hsv;
    }

    private void Set(XamlColourHsv hsv, string? source)
    {
        if (hsv == _hsv && source is null) return;
        _hsv = hsv;
        Show(source);
    }

    private void Show(string? source)
    {
        var colour = Colour;
        _updating = true;
        try
        {
            if (source is not nameof(Red)) Red = colour.R;
            if (source is not nameof(Green)) Green = colour.G;
            if (source is not nameof(Blue)) Blue = colour.B;
            if (source is not nameof(Alpha)) Alpha = colour.A;
            if (source is not nameof(Hex))
            {
                Hex = XamlColourFormat.Format(colour, Original.Form == XamlColourForm.Named ? Original with { Form = XamlColourForm.Hex8 } : Original);
                HexIsValid = true;
            }
        }
        finally
        {
            _updating = false;
        }
        OnPropertyChanged(nameof(Colour));
        OnPropertyChanged(nameof(Hue));
        OnPropertyChanged(nameof(Saturation));
        OnPropertyChanged(nameof(Value));
        UpdateKeys();
    }

    private void UpdateKeys()
    {
        var keys = _keysByColour.TryGetValue(Colour, out var found) ? found : [];
        if (keys.SequenceEqual(MatchingKeys)) return;
        MatchingKeys = keys;
        SelectedKey = keys.Contains(SelectedKey ?? "") ? SelectedKey : keys.FirstOrDefault();
    }

    /// <summary>
    /// The text to put in place of the original: a resource reference when one is chosen (DynamicResource when <paramref name="documentText"/>
    /// refers to that key dynamically more often than statically), else the colour in the original's form. Null when nothing changed.
    /// </summary>
    public string? Replacement(string documentText)
    {
        if (UseResource && CanUseResource && SelectedKey is { } key && XamlColourScanner.ResourceReferenceText(key, documentText) is { } reference)
            return reference;
        return Colour == Original.Colour ? null : XamlColourFormat.Format(Colour, Original);
    }
}
