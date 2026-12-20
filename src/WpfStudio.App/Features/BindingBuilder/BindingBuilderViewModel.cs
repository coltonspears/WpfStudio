using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.ViewModels;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Xaml;

namespace WpfStudio.App.Features.BindingBuilder;

/// <summary>What the binding builder needs from the shell.</summary>
public interface IBindingBuilderHost
{
    /// <summary>The editor the command means: the active one, or the one last used before a tool pane took the focus.</summary>
    EditorViewModel? BindingBuilderEditor { get; }
    bool IsOpenDocument(EditorViewModel editor);
    /// <summary>The solution's WPF index, for the converters and resources of the application's dictionaries; null before it is built.</summary>
    WpfIndexSnapshot? WpfIndex { get; }
    void ShowStatus(string status);
    /// <summary>The form opened or closed, so the shell can show it and the designer's native preview can step aside.</summary>
    void BindingBuilderOverlayChanged();
    void ReportFault(Exception fault);
}

/// <summary>Where the binding reads from.</summary>
public enum BindingBuilderSourceKind { DataContext, ElementName, Relative, Resource, AsWritten }

/// <summary>One entry of a dropdown: the value written, the text shown and a hint beside it.</summary>
public sealed record BindingBuilderChoice<T>(T Value, string Label, string? Detail = null)
{
    public override string ToString() => Label;
}

/// <summary>A property the path can continue with: its name, the whole path it makes and its type as C# writes it.</summary>
public sealed record BindingBuilderPathChoice(string Name, string Path, string? Type)
{
    public override string ToString() => Path;
}

/// <summary>
/// Edit binding (WPF menu): a form for the <c>{Binding}</c> of the attribute at the caret, with a dropdown wherever the valid values are known.
/// Opening reads the binding as written; a literal or empty value starts a new one. Apply writes the shortest correct markup over the
/// attribute's value as one undo step, keeping the parts the form does not edit as they were written.
/// </summary>
public sealed partial class BindingBuilderViewModel(IBindingBuilderHost host) : ObservableObject
{
    private static readonly HashSet<string> Inputs = new(StringComparer.Ordinal)
    {
        nameof(SourceKind), nameof(ElementName), nameof(RelativeMode), nameof(AncestorType), nameof(AncestorLevel), nameof(SourceResource), nameof(Path),
        nameof(Mode), nameof(UpdateSourceTrigger), nameof(Converter), nameof(ConverterParameter), nameof(StringFormat), nameof(FallbackValue),
        nameof(TargetNullValue), nameof(Delay), nameof(ValidatesOnDataErrors), nameof(ValidatesOnNotifyDataErrors), nameof(NotifyOnValidationError),
    };

    /// <summary>The inputs that change what the path's suggestions come from.</summary>
    private static readonly HashSet<string> SourceInputs = new(StringComparer.Ordinal)
        { nameof(SourceKind), nameof(ElementName), nameof(RelativeMode), nameof(AncestorType), nameof(AncestorLevel), nameof(SourceResource), nameof(Path) };

    private static readonly string[] Computed =
    [
        nameof(Preview), nameof(Problem), nameof(Notes), nameof(StringFormatSample), nameof(IsElementNameSource), nameof(IsRelativeSource),
        nameof(IsAncestorSource), nameof(IsResourceSource), nameof(IsAsWrittenSource), nameof(AncestorNote),
    ];

    /// <summary>Types whose members are not worth stepping into.</summary>
    private static readonly HashSet<string> Simple = new(StringComparer.Ordinal)
    {
        "string", "bool", "char", "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal", "object",
        "DateTime", "DateTimeOffset", "DateOnly", "TimeOnly", "TimeSpan", "Guid",
    };

    private EditorViewModel? _editor;
    private BindingBuilderTarget? _target;
    private BindingBuilderMarkup _original = new();
    private string? _defaultMode;
    private string? _replaces;
    private double _shownDelay;
    private bool _shownValidatesOnDataErrors, _shownValidatesOnNotifyDataErrors, _shownNotifyOnValidationError;
    private bool _filling;
    private bool _suggesting;
    private int _generation;
    private CancellationTokenSource? _members;
    private string? _membersKey;
    private bool _membersAsked;
    private IReadOnlyList<BindingBuilderPathChoice> _entries = [];

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    partial void OnIsOpenChanged(bool value) => host.BindingBuilderOverlayChanged();

    /// <summary>The bound property: "TextBox.Text", or "Grid.Row on Button".</summary>
    [ObservableProperty]
    public partial string Subtitle { get; private set; } = "";

    /// <summary>The last refusal of Apply; empty when all is well.</summary>
    [ObservableProperty]
    public partial string Error { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<BindingBuilderChoice<BindingBuilderSourceKind>> SourceKinds { get; private set; } = [];

    [ObservableProperty]
    public partial BindingBuilderChoice<BindingBuilderSourceKind>? SourceKind { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> ElementNames { get; private set; } = [];

    [ObservableProperty]
    public partial string? ElementName { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<BindingBuilderChoice<BindingBuilderRelativeMode>> RelativeModes { get; private set; } = [];

    [ObservableProperty]
    public partial BindingBuilderChoice<BindingBuilderRelativeMode>? RelativeMode { get; set; }

    /// <summary>The elements above this one in the file, nearest first; the type can also be typed.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> AncestorTypes { get; private set; } = [];

    [ObservableProperty]
    public partial string AncestorType { get; set; } = "";

    [ObservableProperty]
    public partial double AncestorLevel { get; set; } = 1;

    [ObservableProperty]
    public partial IReadOnlyList<BindingBuilderChoice<string>> SourceResources { get; private set; } = [];

    [ObservableProperty]
    public partial BindingBuilderChoice<string>? SourceResource { get; set; }

    [ObservableProperty]
    public partial string Path { get; set; } = "";

    /// <summary>The properties the path can continue with after its last dot, from the language worker.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<BindingBuilderPathChoice> PathSuggestions { get; private set; } = [];

    /// <summary>Why there are no suggestions, when there are none.</summary>
    [ObservableProperty]
    public partial string PathNote { get; private set; } = "";

    /// <summary>The type of the property the path ends in, when the suggestions know it.</summary>
    [ObservableProperty]
    public partial string? PathType { get; private set; }

    [ObservableProperty]
    public partial bool IsPathDropDownOpen { get; set; }

    /// <summary>Asks the view to put the focus in the path box; the view clears it.</summary>
    [ObservableProperty]
    public partial bool FocusPath { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<BindingBuilderChoice<string?>> Modes { get; private set; } = [];

    [ObservableProperty]
    public partial BindingBuilderChoice<string?>? Mode { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<BindingBuilderChoice<string?>> UpdateSourceTriggers { get; private set; } = [];

    [ObservableProperty]
    public partial BindingBuilderChoice<string?>? UpdateSourceTrigger { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<BindingBuilderChoice<string?>> Converters { get; private set; } = [];

    [ObservableProperty]
    public partial BindingBuilderChoice<string?>? Converter { get; set; }

    [ObservableProperty]
    public partial string ConverterParameter { get; set; } = "";

    /// <summary>The .NET format, such as <c>{0:N2}</c>; the <c>{}</c> escape XAML needs is added on writing.</summary>
    [ObservableProperty]
    public partial string StringFormat { get; set; } = "";

    [ObservableProperty]
    public partial string FallbackValue { get; set; } = "";

    [ObservableProperty]
    public partial string TargetNullValue { get; set; } = "";

    /// <summary>Milliseconds to wait after the last change before the value goes back to the source.</summary>
    [ObservableProperty]
    public partial double Delay { get; set; }

    [ObservableProperty]
    public partial bool ValidatesOnDataErrors { get; set; }

    [ObservableProperty]
    public partial bool ValidatesOnNotifyDataErrors { get; set; } = true;

    [ObservableProperty]
    public partial bool NotifyOnValidationError { get; set; }

    public static IReadOnlyList<string> StringFormatPresets => BindingBuilderFormats.Presets;

    public bool IsElementNameSource => SourceKind?.Value == BindingBuilderSourceKind.ElementName;
    public bool IsRelativeSource => SourceKind?.Value == BindingBuilderSourceKind.Relative;
    public bool IsAncestorSource => IsRelativeSource && RelativeMode?.Value == BindingBuilderRelativeMode.FindAncestor;
    public bool IsResourceSource => SourceKind?.Value == BindingBuilderSourceKind.Resource;
    public bool IsAsWrittenSource => SourceKind?.Value == BindingBuilderSourceKind.AsWritten;

    /// <summary>The source parts of the binding as written, kept when the form cannot edit them.</summary>
    public string AsWrittenSource => string.Join(", ", new[] { ("ElementName", _original.ElementName), ("RelativeSource", _original.RelativeSource), ("Source", _original.Source) }
        .Where(part => part.Item2 is not null).Select(part => part.Item1 + "=" + BindingBuilderMarkup.Value(part.Item2!)));

    /// <summary>The parts the form does not edit, which Apply keeps as written.</summary>
    public string Kept => _original.Others.Count == 0 ? "" : "Kept as written: " + string.Join(", ", _original.Others);
    public string PathTypeText => PathType is null ? "" : "Type: " + PathType;
    /// <summary>What the format shows for a sample value of the path's type.</summary>
    public string StringFormatSample => BindingBuilderMarkup.IsMarkup(StringFormat) ? "" : BindingBuilderFormats.Sample(StringFormat, PathType);

    /// <summary>The attribute as Apply writes it.</summary>
    public string Preview => _target is { } target ? $"{target.Attribute}={target.Quote}{target.Encode(Build().Write())}{target.Quote}" : "";

    /// <summary>What has to be chosen before Apply; empty when the binding can be written.</summary>
    public string Problem
    {
        get
        {
            if (_target is null) return "";
            if (SourceProblem() is { Length: > 0 } problem) return problem;
            var path = Path.Trim();
            return path.Length > 1 && path.EndsWith('.') ? "Choose a property after the last dot, or remove the dot." : "";
        }
    }

    /// <summary>What the chosen kind of source still needs; empty when it is complete.</summary>
    private string SourceProblem() => SourceKind?.Value switch
    {
        BindingBuilderSourceKind.ElementName when string.IsNullOrWhiteSpace(ElementName) =>
            ElementNames.Count == 0 ? "No element in this scope has a name. Give one an x:Name, or choose another source." : "Choose the element to bind to.",
        BindingBuilderSourceKind.Relative when RelativeMode is null => "Choose what the binding is relative to.",
        BindingBuilderSourceKind.Relative when IsAncestorSource && string.IsNullOrWhiteSpace(AncestorType) => "Choose or type the ancestor's type.",
        BindingBuilderSourceKind.Resource when SourceResource is null =>
            SourceResources.Count == 0 ? "No keyed resource here can be a source. Choose another source." : "Choose the resource to bind to.",
        _ => "",
    };

    public bool CanApply => IsOpen && Problem.Length == 0;

    /// <summary>Things worth knowing that do not stop Apply, one per line.</summary>
    public string Notes
    {
        get
        {
            var notes = new List<string>();
            if (_replaces is { } replaced) notes.Add($"Apply replaces the current value, {(replaced.Length > 60 ? replaced[..57] + "…" : replaced)}.");
            var mode = Mode?.Value ?? _defaultMode;
            bool writesBack = mode is "TwoWay" or "OneWayToSource";
            if (writesBack && Path.Trim().Length == 0 && SourceKind?.Value is not BindingBuilderSourceKind.AsWritten)
                notes.Add($"A {mode} binding needs a path. Pick one, or set Mode to OneWay.");
            if (mode is "OneWay" or "OneTime" && (UpdateSourceTrigger?.Value is not null || Delay > 0))
                notes.Add("UpdateSourceTrigger and Delay only matter when the binding writes back, as TwoWay and OneWayToSource do.");
            return string.Join("\n", notes);
        }
    }

    /// <summary>How many elements of the ancestor type are above this one in the file, when that tells something.</summary>
    public string AncestorNote
    {
        get
        {
            if (!IsAncestorSource || _target is not { } target || AncestorType.Trim() is not { Length: > 0 } type) return "";
            int count = target.Ancestors.Count(ancestor => ancestor == type);
            if (count == 0) return $"No {type} is above this element in this file. WPF looks further up at run time, such as the control a template is applied to.";
            return AncestorLevel > count ? $"Only {count} {type} {(count == 1 ? "is" : "are")} above this element in this file." : "";
        }
    }

    /// <summary>Opens on the attribute at the caret of the current XAML editor; says in the status bar why when there is none.</summary>
    public async Task OpenAsync()
    {
        if (IsOpen) return;
        var editor = host.BindingBuilderEditor;
        if (editor is null || !editor.IsXaml)
        {
            host.ShowStatus("Edit binding: open a XAML file and put the caret in an attribute's value.");
            return;
        }
        if (editor.IsReadOnly)
        {
            host.ShowStatus("Edit binding: this file is read-only.");
            return;
        }
        int generation = ++_generation;
        var text = editor.State.Content;
        var caret = editor.State.CaretOffset;
        var read = await Task.Run(() => BindingBuilderTarget.Read(text, caret));
        if (generation != _generation) return;
        if (read.Target is not { } target)
        {
            host.ShowStatus("Edit binding: " + read.Error);
            return;
        }
        var defaults = await DefaultsAsync(target);
        if (generation != _generation) return;
        if (!host.IsOpenDocument(editor) || editor.State.Content != text)
        {
            host.ShowStatus("Edit binding: the file changed while it was read. Choose Edit binding again.");
            return;
        }
        _editor = editor;
        Fill(target, defaults, host.WpfIndex, editor.State.Path);
        IsOpen = true;
        Refresh();
        RequestMembers();
    }

    /// <summary>The default Mode and UpdateSourceTrigger of the bound WPF property; nulls for a property of another library or one not found.</summary>
    private static async Task<(string? Mode, string? UpdateSourceTrigger)> DefaultsAsync(BindingBuilderTarget target)
    {
        if (!target.PropertyOwnerIsPresentation) return default;
        try
        {
            await Task.Run(BindingBuilderPropertyDefaults.Warm);
            return BindingBuilderPropertyDefaults.Of(target.ElementLocalName, target.PropertyOwner, target.Property);
        }
        // Reading WPF's metadata runs the property owner's static constructor; a failure there only costs the "(default: …)" hint.
        catch (Exception exception) when (exception is TypeInitializationException or InvalidOperationException)
        {
            return default;
        }
    }

    /// <summary>Fills every field from the attribute as read, with nothing reacting until all are set.</summary>
    private void Fill(BindingBuilderTarget target, (string? Mode, string? UpdateSourceTrigger) defaults, WpfIndexSnapshot? index, string path)
    {
        _filling = true;
        try
        {
            _target = target;
            var binding = target.Binding;
            _original = binding ?? new BindingBuilderMarkup { Name = target.PresentationPrefix + "Binding" };
            _defaultMode = defaults.Mode;
            _replaces = binding is null && target.Value.Trim().Length > 0 ? target.Value.Trim() : null;
            Error = "";
            Subtitle = target.Title;
            _entries = [];
            PathSuggestions = [];
            PathType = null;
            PathNote = "";
            IsPathDropDownOpen = false;

            var resources = Resources(target, index, path);
            var converterTypes = index is null ? null : (IReadOnlySet<string>)index.Items.Where(item => item.Kind == "Converter" && item.Key is null).Select(item => item.Name).ToHashSet(StringComparer.Ordinal);
            var relative = BindingBuilderRelativeSource.Parse(_original.RelativeSource);
            var sourceKey = BindingBuilderMarkup.StaticResourceKey(_original.Source);
            var kind = (_original.ElementName, _original.RelativeSource, _original.Source) switch
            {
                (null, null, null) => BindingBuilderSourceKind.DataContext,
                ({ } name, null, null) when name.Length > 0 && !BindingBuilderMarkup.IsMarkup(name) => BindingBuilderSourceKind.ElementName,
                (null, not null, null) when relative is not null => BindingBuilderSourceKind.Relative,
                (null, null, not null) when sourceKey is not null => BindingBuilderSourceKind.Resource,
                _ => BindingBuilderSourceKind.AsWritten,
            };
            SourceKinds =
            [
                new(BindingBuilderSourceKind.DataContext, "Data context", "The DataContext this element inherits"),
                new(BindingBuilderSourceKind.ElementName, "Element by name", "Another element with an x:Name"),
                new(BindingBuilderSourceKind.Relative, "Relative source", "This element, its templated parent or an ancestor"),
                new(BindingBuilderSourceKind.Resource, "Resource", "A keyed resource, as Source={StaticResource …}"),
                .. kind == BindingBuilderSourceKind.AsWritten ? [new BindingBuilderChoice<BindingBuilderSourceKind>(BindingBuilderSourceKind.AsWritten, "As written", "A source the form cannot edit, kept")] : Array.Empty<BindingBuilderChoice<BindingBuilderSourceKind>>(),
            ];
            SourceKind = SourceKinds.First(choice => choice.Value == kind);

            ElementNames = kind == BindingBuilderSourceKind.ElementName && !target.Names.Contains(_original.ElementName!) ? [.. target.Names, _original.ElementName!] : target.Names;
            ElementName = kind == BindingBuilderSourceKind.ElementName ? _original.ElementName : null;

            RelativeModes =
            [
                new(BindingBuilderRelativeMode.Self, "This element (Self)"),
                .. target.InTemplate || relative?.Mode == BindingBuilderRelativeMode.TemplatedParent
                    ? [new BindingBuilderChoice<BindingBuilderRelativeMode>(BindingBuilderRelativeMode.TemplatedParent, "The templated parent")] : Array.Empty<BindingBuilderChoice<BindingBuilderRelativeMode>>(),
                new(BindingBuilderRelativeMode.FindAncestor, "An ancestor of type…"),
            ];
            RelativeMode = RelativeModes.FirstOrDefault(choice => choice.Value == (relative?.Mode ?? BindingBuilderRelativeMode.FindAncestor));
            AncestorTypes = [.. target.Ancestors.Distinct(StringComparer.Ordinal)];
            // The outermost element is the usual target: the window or user control whose DataContext the view model is.
            AncestorType = relative?.AncestorType ?? target.Ancestors.LastOrDefault() ?? "";
            AncestorLevel = relative?.AncestorLevel ?? 1;

            var sources = resources.Where(resource => !resource.Resource.IsConverter(converterTypes) && IsSourceType(resource.Resource.Type))
                .Select(resource => new BindingBuilderChoice<string>(resource.Resource.Key, resource.Resource.Key, resource.Detail)).ToList();
            if (sourceKey is not null && !sources.Any(choice => choice.Value == sourceKey)) sources.Add(new(sourceKey, sourceKey, "Not found in this file or the application's dictionaries"));
            SourceResources = sources;
            SourceResource = sourceKey is null ? null : sources.First(choice => choice.Value == sourceKey);

            Path = _original.Path ?? "";

            Modes = Choices(defaults.Mode, BindingBuilderMarkup.Modes, _original.Mode);
            Mode = Modes.First(choice => choice.Value == Normal(_original.Mode));
            UpdateSourceTriggers = Choices(defaults.UpdateSourceTrigger, BindingBuilderMarkup.UpdateSourceTriggers, _original.UpdateSourceTrigger);
            UpdateSourceTrigger = UpdateSourceTriggers.First(choice => choice.Value == Normal(_original.UpdateSourceTrigger));

            var converters = new List<BindingBuilderChoice<string?>> { new(null, "(none)") };
            converters.AddRange(resources.Where(resource => resource.Resource.IsConverter(converterTypes))
                .Select(resource => new BindingBuilderChoice<string?>(BindingBuilderMarkup.StaticResource(resource.Resource.Key, target.PresentationPrefix), resource.Resource.Key, resource.Detail)));
            var converter = converters.FirstOrDefault(choice => _original.Converter is { } written
                && (choice.Value == written || choice.Value is not null && BindingBuilderMarkup.StaticResourceKey(choice.Value) is { } key && key == BindingBuilderMarkup.StaticResourceKey(written)));
            if (_original.Converter is { } original && converter is null)
                converters.Add(converter = new(original, BindingBuilderMarkup.StaticResourceKey(original) ?? original, "As written"));
            Converters = converters;
            Converter = converter ?? converters[0];

            ConverterParameter = _original.ConverterParameter ?? "";
            StringFormat = BindingBuilderMarkup.FormatOf(_original.StringFormat) ?? _original.StringFormat ?? "";
            FallbackValue = _original.FallbackValue ?? "";
            TargetNullValue = _original.TargetNullValue ?? "";
            Delay = _shownDelay = int.TryParse(_original.Delay, NumberStyles.None, CultureInfo.InvariantCulture, out var delay) ? delay : 0;
            ValidatesOnDataErrors = _shownValidatesOnDataErrors = _original.ValidatesOnDataErrors == "True";
            ValidatesOnNotifyDataErrors = _shownValidatesOnNotifyDataErrors = _original.ValidatesOnNotifyDataErrors != "False";
            NotifyOnValidationError = _shownNotifyOnValidationError = _original.NotifyOnValidationError == "True";
        }
        finally
        {
            _filling = false;
        }
        OnPropertyChanged(nameof(AsWrittenSource));
        OnPropertyChanged(nameof(Kept));
    }

    /// <summary>"(default)" first, showing the property's default when known, then the valid values, then a value written that is none of them.</summary>
    private static IReadOnlyList<BindingBuilderChoice<string?>> Choices(string? fallback, IReadOnlyList<string> values, string? written)
    {
        var choices = new List<BindingBuilderChoice<string?>> { new(null, fallback is null ? "(default)" : $"(default: {fallback})") };
        choices.AddRange(values.Select(value => new BindingBuilderChoice<string?>(value, value)));
        if (Normal(written) is { } other && !values.Contains(other)) choices.Add(new(other, other, "As written"));
        return choices;
    }

    private static string? Normal(string? value) => string.IsNullOrEmpty(value) || value == "Default" ? null : value;

    /// <summary>Keyed resources a value can be taken from: not styles, templates, brushes, colours or animations.</summary>
    private static bool IsSourceType(string type) =>
        type != "Style" && !type.EndsWith("Template", StringComparison.Ordinal) && !type.EndsWith("Brush", StringComparison.Ordinal) && type is not ("Color" or "Storyboard");

    /// <summary>
    /// The keyed resources a StaticResource on this element can reach: those of this file above it, nearest first, then those of the
    /// application and its resource dictionaries in the WPF index.
    /// </summary>
    private static List<(BindingBuilderResource Resource, string Detail)> Resources(BindingBuilderTarget target, WpfIndexSnapshot? index, string path)
    {
        var resources = target.Resources.Select(resource => (Resource: resource, Detail: resource.Type)).ToList();
        if (index is null) return resources;
        var keys = target.Resources.Select(resource => resource.Key).ToHashSet(StringComparer.Ordinal);
        var shared = index.Items.Where(item => item.Line == 1 && item.Key is null && item.Kind is "Application" or "ResourceDictionary")
            .Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        shared.Remove(path);
        foreach (var item in index.Items.Where(item => item.Key is { Length: > 0 } && shared.Contains(item.Path))
            .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase).Take(1000))
        {
            if (keys.Add(item.Key!)) resources.Add((new(item.Key!, item.Kind, item.Path), item.Kind + " · " + System.IO.Path.GetFileName(item.Path)));
        }
        return resources;
    }

    /// <summary>The binding the form describes, built over the one read so the parts it does not edit stay as written.</summary>
    private BindingBuilderMarkup Build()
    {
        var path = Path.Trim();
        var markup = Sources(_original) with
        {
            Path = path.Length == 0 ? null : path,
            Mode = Mode?.Value,
            UpdateSourceTrigger = UpdateSourceTrigger?.Value,
            Converter = Converter?.Value,
            ConverterParameter = Text(_original.ConverterParameter, _original.ConverterParameter ?? "", ConverterParameter),
            StringFormat = StringFormat == (BindingBuilderMarkup.FormatOf(_original.StringFormat) ?? _original.StringFormat ?? "") ? _original.StringFormat
                : BindingBuilderMarkup.IsMarkup(StringFormat) ? StringFormat : BindingBuilderMarkup.StringFormatValue(StringFormat),
            FallbackValue = Text(_original.FallbackValue, _original.FallbackValue ?? "", FallbackValue),
            TargetNullValue = Text(_original.TargetNullValue, _original.TargetNullValue ?? "", TargetNullValue),
            Delay = Delay == _shownDelay ? _original.Delay : Delay <= 0 ? null : ((long)Delay).ToString(CultureInfo.InvariantCulture),
            ValidatesOnDataErrors = ValidatesOnDataErrors == _shownValidatesOnDataErrors ? _original.ValidatesOnDataErrors : ValidatesOnDataErrors ? "True" : null,
            ValidatesOnNotifyDataErrors = ValidatesOnNotifyDataErrors == _shownValidatesOnNotifyDataErrors ? _original.ValidatesOnNotifyDataErrors : ValidatesOnNotifyDataErrors ? null : "False",
            NotifyOnValidationError = NotifyOnValidationError == _shownNotifyOnValidationError ? _original.NotifyOnValidationError : NotifyOnValidationError ? "True" : null,
        };
        return markup;

        // Untouched text keeps the value as read, markup and escapes included; a cleared box leaves the part out.
        static string? Text(string? original, string shown, string current) => current == shown ? original : current.Length == 0 ? null : current;
    }

    /// <summary><paramref name="markup"/> with the source the form describes: ElementName, RelativeSource or Source, or none for the data context.</summary>
    private BindingBuilderMarkup Sources(BindingBuilderMarkup markup) => SourceKind?.Value switch
    {
        BindingBuilderSourceKind.ElementName => markup with { ElementName = ElementName?.Trim() is { Length: > 0 } name ? name : null, RelativeSource = null, Source = null },
        BindingBuilderSourceKind.Relative => markup with { ElementName = null, RelativeSource = Relative()?.Write(_target?.PresentationPrefix ?? ""), Source = null },
        BindingBuilderSourceKind.Resource => markup with { ElementName = null, RelativeSource = null, Source = SourceResource is { } resource ? BindingBuilderMarkup.StaticResource(resource.Value, _target?.PresentationPrefix ?? "") : null },
        BindingBuilderSourceKind.AsWritten => markup with { ElementName = _original.ElementName, RelativeSource = _original.RelativeSource, Source = _original.Source },
        _ => markup with { ElementName = null, RelativeSource = null, Source = null },
    };

    private BindingBuilderRelativeSource? Relative() => RelativeMode?.Value switch
    {
        BindingBuilderRelativeMode.Self => new(BindingBuilderRelativeMode.Self),
        BindingBuilderRelativeMode.TemplatedParent => new(BindingBuilderRelativeMode.TemplatedParent),
        BindingBuilderRelativeMode.FindAncestor when AncestorType.Trim() is { Length: > 0 } type => new(BindingBuilderRelativeMode.FindAncestor, type, Math.Max(1, (int)AncestorLevel)),
        _ => null,
    };

    /// <summary>Writes the binding over the attribute's value as one undo step, then goes back to the editor.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void Apply()
    {
        if (!CanApply || _editor is not { } editor || _target is not { } target) return;
        if (!host.IsOpenDocument(editor))
        {
            Error = "The file was closed. Cancel, then open it and choose Edit binding again.";
            return;
        }
        var text = editor.State.Content;
        if (target.ValueEnd > text.Length || !text.AsSpan(target.ElementStart).StartsWith(target.StartTag, StringComparison.Ordinal))
        {
            Error = "The element changed since the form opened. Cancel, then choose Edit binding again.";
            return;
        }
        var value = target.Encode(Build().Write());
        bool unchanged = text.AsSpan(target.ValueStart, target.ValueEnd - target.ValueStart).SequenceEqual(value);
        if (!unchanged) editor.ApplySteps([[new TextReplacement(target.ValueStart, target.ValueEnd - target.ValueStart, value)]]);
        host.ShowStatus(unchanged ? "Edit binding: the binding is unchanged." : $"Edit binding: wrote the binding of {target.Title}. Ctrl+Z undoes it.");
        Close(target.ValueStart + 1);
    }

    [RelayCommand]
    private void Cancel() => Close(null);

    /// <summary>Continues the path into the members of the property it ends in.</summary>
    [RelayCommand(CanExecute = nameof(CanStepInto))]
    private void StepInto()
    {
        if (!CanStepInto()) return;
        Path = Path.Trim() + ".";
        FocusPath = true;
        IsPathDropDownOpen = true;
    }

    private bool CanStepInto() => IsOpen && PathType is { } type && !Simple.Contains(type.TrimEnd('?')) && !Path.Trim().EndsWith('.');

    private void Close(int? caret)
    {
        if (!IsOpen) return;
        _generation++;
        _members?.Cancel();
        _members = null;
        _membersKey = null;
        _membersAsked = false;
        IsPathDropDownOpen = false;
        IsOpen = false;
        var editor = _editor;
        _editor = null;
        // Back to the editor, its caret in the value just written or where it was.
        if (editor is not null && host.IsOpenDocument(editor)) editor.Navigate(caret ?? editor.State.CaretOffset);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_filling || e.PropertyName is not { } name || _suggesting && name == nameof(Path)) return;
        if (Inputs.Contains(name))
        {
            Refresh();
            if (SourceInputs.Contains(name)) RequestMembers();
        }
        else if (name == nameof(PathType))
        {
            OnPropertyChanged(nameof(PathTypeText));
            OnPropertyChanged(nameof(StringFormatSample));
            StepIntoCommand.NotifyCanExecuteChanged();
        }
        else if (name == nameof(IsOpen))
        {
            ApplyCommand.NotifyCanExecuteChanged();
            StepIntoCommand.NotifyCanExecuteChanged();
        }
    }

    private void Refresh()
    {
        Error = "";
        foreach (var name in Computed) OnPropertyChanged(name);
        ApplyCommand.NotifyCanExecuteChanged();
        StepIntoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The path before its last dot (outside parentheses and brackets) and the member after it.</summary>
    private static (string Prefix, string Member) Split(string path)
    {
        int depth = 0;
        for (int i = path.Length - 1; i >= 0; i--)
        {
            char c = path[i];
            if (c is ')' or ']') depth++;
            else if (c is '(' or '[') depth--;
            else if (c == '.' && depth == 0) return (path[..i], path[(i + 1)..]);
        }
        return ("", path);
    }

    /// <summary>
    /// Asks the language worker for the members after the path's last dot when that prefix or the source changed; otherwise only looks up the
    /// type of the member the path ends in. The first question of an opening goes at once, later ones after a short pause in typing.
    /// </summary>
    private void RequestMembers()
    {
        if (!IsOpen || _target is not { } target || _editor is not { } editor) return;
        var (prefix, _) = Split(Path.Trim());
        var sources = SourceProblem().Length > 0 ? null : Sources(new BindingBuilderMarkup { Name = _original.Name });
        var key = sources is null ? null : prefix + "\n" + sources.Write();
        if (key is not null && key == _membersKey)
        {
            ShowPathType();
            return;
        }
        // Suggestions for another prefix or source would write a wrong path when picked.
        _membersKey = key;
        _members?.Cancel();
        _members = null;
        _entries = [];
        SetSuggestions([]);
        PathNote = "";
        PathType = null;
        if (sources is null) return;
        var load = _members = new CancellationTokenSource();
        bool immediate = !_membersAsked;
        _membersAsked = true;
        LoadMembersAsync(editor, target, prefix, sources, immediate, _generation, load.Token).Forget(host.ReportFault);
    }

    private async Task LoadMembersAsync(EditorViewModel editor, BindingBuilderTarget target, string prefix, BindingBuilderMarkup sources, bool immediate, int generation, CancellationToken token)
    {
        try
        {
            if (!immediate) await Task.Delay(250, token);
            if (target.PathQuery(editor.State.Content, sources, prefix) is not { } query)
            {
                Show(generation, token, [], prefix.Length > 0 ? "Suggestions need a plain path before the last dot. Type the rest." : "Suggestions are not available. Type the path.");
                return;
            }
            var (available, items, status) = await editor.BindingBuilderMembersAsync(query.Text, query.Position, token);
            var entries = items.Where(entry => entry.Tags.Contains("Property") && !entry.DisplayText.Contains(':') && !entry.DisplayText.Contains('.'))
                .Select(entry => new BindingBuilderPathChoice(entry.DisplayText, prefix.Length == 0 ? entry.DisplayText : prefix + "." + entry.DisplayText, TypeOf(entry.Description)))
                .ToArray();
            string note = entries.Length > 0 ? ""
                : !available || status is not null && items.Count == 0 ? (status ?? "Suggestions are not available.") + " Type the path; it is written as typed."
                : prefix.Length > 0 ? $"No properties found under {prefix}. Type the path."
                : SourceKind?.Value is BindingBuilderSourceKind.DataContext or null && !target.HasDataContext ? "Set d:DataContext to get suggestions. The path can still be typed."
                : "No properties found for this source. Type the path.";
            Show(generation, token, entries, note);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private void Show(int generation, CancellationToken token, IReadOnlyList<BindingBuilderPathChoice> entries, string note)
    {
        if (token.IsCancellationRequested || generation != _generation || !IsOpen) return;
        _entries = entries;
        SetSuggestions(entries);
        PathNote = note;
        ShowPathType();
    }

    /// <summary>
    /// Replaces the path's suggestions. An editable ComboBox empties its text when the item it shows leaves its list, and the binding would
    /// pass that on: the path is put back, with nothing reacting in between.
    /// </summary>
    private void SetSuggestions(IReadOnlyList<BindingBuilderPathChoice> entries)
    {
        var path = Path;
        _suggesting = true;
        try
        {
            PathSuggestions = entries;
            Path = path;
        }
        finally
        {
            _suggesting = false;
        }
    }

    /// <summary>The type of the member the path ends in, from the suggestions for its prefix.</summary>
    private void ShowPathType()
    {
        var (_, member) = Split(Path.Trim());
        PathType = member.Length == 0 ? null : _entries.FirstOrDefault(entry => entry.Name == member)?.Type;
    }

    /// <summary>"string" from the description "string Customer.Name": the type is everything before the last space, generic arguments included.</summary>
    private static string? TypeOf(string? description)
    {
        if (description is null) return null;
        int space = description.LastIndexOf(' ');
        return space > 0 ? description[..space] : null;
    }
}
