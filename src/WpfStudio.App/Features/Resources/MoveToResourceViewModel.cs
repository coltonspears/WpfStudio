using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Resx;

namespace WpfStudio.App.Features.Resources;

/// <summary>
/// A .resx a string can move to: one with a strongly typed class, read when the form opened. <see cref="Unavailable"/> says why
/// it cannot take this string, such as an internal class for XAML, which <c>x:Static</c> cannot reach.
/// </summary>
public sealed record ResxMoveTarget(ResxClassInfo Info, string AssemblyName, ResxFile Neutral, string? DesignerText, string ProjectName, string? Unavailable = null)
{
    public string ResxPath => Info.ResxPath;
    public string Name => Path.GetFileName(ResxPath);
    public ResxClassOptions Options => Info.Options!;
    /// <summary>"Strings.resx · MyApp · public MyApp.Localization.Strings".</summary>
    public string Display => $"{Name} · {ProjectName} · {(Options.IsPublic ? "public" : "internal")} {Options.FullName}";
    public bool IsAvailable => Unavailable is null;
}

/// <summary>What the user chose in the form: where the string goes and under which name, or an existing name with the same text.</summary>
public sealed record MoveToResourceChoice(ResxMoveTarget Target, string Key, string Value, bool UseExisting);

/// <summary>
/// The "Move to resource" form: the target .resx, the name (suggested from the text and checked as it is typed), the value, and
/// a note when the target already has the same text under another name.
/// </summary>
public sealed partial class MoveToResourceViewModel : ObservableObject
{
    private TaskCompletionSource<MoveToResourceChoice?>? _completion;
    private bool _keyEdited;
    private bool _suggesting;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    /// <summary>Raised when the form opens or closes, so the designer's native preview can step aside.</summary>
    public event Action? OpenChanged;
    partial void OnIsOpenChanged(bool value) => OpenChanged?.Invoke();

    [ObservableProperty]
    public partial string Source { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<ResxMoveTarget> Targets { get; private set; } = [];

    [ObservableProperty]
    public partial ResxMoveTarget? Target { get; set; }

    [ObservableProperty]
    public partial string Key { get; set; } = "";

    /// <summary>The text as the literal holds it, carriage returns included, so the generated property returns the same string.</summary>
    [ObservableProperty]
    public partial string Value { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
    public partial string Error { get; private set; } = "";

    /// <summary>A name that already holds the same text in the target; empty when none does.</summary>
    [ObservableProperty]
    public partial string ExistingKey { get; private set; } = "";

    public string ExistingNote => ExistingKey.Length == 0 ? "" : $"{ExistingKey} already holds this text.";
    public string AcceptLabel => IsExisting ? $"Use {Key}" : "Move";
    private bool IsExisting => Target?.Neutral.Find(Key) is { IsString: true } entry && entry.Value == Value;

    partial void OnTargetChanged(ResxMoveTarget? value)
    {
        if (!_keyEdited) Suggest();
        Validate();
    }

    partial void OnKeyChanged(string value)
    {
        if (!_suggesting) _keyEdited = true;
        Validate();
    }

    partial void OnValueChanged(string value)
    {
        if (!_keyEdited) Suggest();
        Validate();
    }

    partial void OnExistingKeyChanged(string value) => OnPropertyChanged(nameof(ExistingNote));

    /// <summary>Opens the form and completes with the choice, or null when it was cancelled.</summary>
    public Task<MoveToResourceChoice?> ShowAsync(string source, IReadOnlyList<ResxMoveTarget> targets, string value)
    {
        _completion?.TrySetResult(null);
        _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _keyEdited = false;
        Source = source;
        Targets = targets;
        Value = value;
        Target = targets.FirstOrDefault(target => target.IsAvailable) ?? targets.FirstOrDefault();
        Suggest();
        Validate();
        IsOpen = true;
        return _completion.Task;
    }

    private void Suggest()
    {
        if (Target is null) return;
        _suggesting = true;
        try
        {
            Key = ResxNames.Suggest(Value, Target.Neutral.Entries.Select(entry => entry.Name));
        }
        finally
        {
            _suggesting = false;
        }
    }

    private void Validate()
    {
        var target = Target;
        var value = Value;
        ExistingKey = target?.Neutral.Entries.FirstOrDefault(entry => entry.IsString && entry.Value == value && entry.Name != Key)?.Name ?? "";
        Error = target is null ? "Choose the .resx the string goes to."
            : target.Unavailable is { } reason ? reason
            : ResxEdits.InvalidCharacter(value) is { } invalid ? invalid
            : IsExisting ? ""
            : ResxNames.Validate(Key, target.Neutral.Entries.Select(entry => entry.Name), stronglyTyped: true) ?? "";
        OnPropertyChanged(nameof(AcceptLabel));
    }

    /// <summary>Takes the name that already holds this text, so nothing is added to the .resx.</summary>
    [RelayCommand]
    private void UseExisting()
    {
        if (ExistingKey.Length == 0) return;
        _suggesting = true;
        try
        {
            Key = ExistingKey;
        }
        finally
        {
            _suggesting = false;
        }
        _keyEdited = true;
        Validate();
    }

    private bool CanAccept() => Error.Length == 0;

    [RelayCommand(CanExecute = nameof(CanAccept))]
    private void Accept()
    {
        Validate();
        if (Error.Length != 0 || Target is null) return;
        var choice = new MoveToResourceChoice(Target, Key, Value, IsExisting);
        IsOpen = false;
        _completion?.TrySetResult(choice);
    }

    [RelayCommand]
    private void Cancel()
    {
        IsOpen = false;
        _completion?.TrySetResult(null);
    }
}
