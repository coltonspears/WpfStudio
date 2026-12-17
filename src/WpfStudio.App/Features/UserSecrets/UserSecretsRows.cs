using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.Features.UserSecrets;

/// <summary>
/// A value that is masked until shown: by its own Show button or by Show all. The mask has a fixed length, so it does not
/// tell how long the value is.
/// </summary>
public abstract partial class UserSecretsMaskedValue : ObservableObject
{
    public const string Mask = "••••••••";

    /// <summary>Shown by its own Show button.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRevealed), nameof(ShowLabel))] public partial bool IsShown { get; set; }
    /// <summary>Shown because Show all is ticked.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsRevealed))] public partial bool ShowAll { get; set; }

    /// <summary>False while the value must stay masked; masking can also be off for a value that does not look secret.</summary>
    public virtual bool IsMasked => true;
    public bool IsRevealed => !IsMasked || IsShown || ShowAll;
    public string ShowLabel => IsShown ? "Hide" : "Show";

    [RelayCommand] private void ToggleShow() => IsShown = !IsShown;
}

/// <summary>One secret of the table. <see cref="OriginalValue"/> is null for a secret added since the file was read.</summary>
public sealed partial class UserSecretsRowViewModel : UserSecretsMaskedValue
{
    private readonly Action _changed;

    public UserSecretsRowViewModel(string key, string value, string? originalValue, Action changed)
    {
        Key = key; OriginalValue = originalValue; _changed = changed;
        Value = value;
    }

    public string Key { get; }
    public string? OriginalValue { get; }
    public bool IsNew => OriginalValue is null;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsChanged), nameof(StateLabel))] public partial string Value { get; set; } = "";
    partial void OnValueChanged(string value) => _changed();
    public bool IsChanged => IsNew || !string.Equals(Value, OriginalValue, StringComparison.Ordinal);
    /// <summary>A word for the row's state that says nothing about the value.</summary>
    public string StateLabel => IsNew ? "New" : IsChanged ? "Changed" : "";
}

/// <summary>
/// A key of one of the project's appsettings files, under the table: overridden by a secret, or looking like a secret kept in
/// the repository. Its value is masked like a secret's when it looks like one.
/// </summary>
public sealed class UserSecretsConfigRowViewModel(string key, string value, string filePath, string? reason, bool isOverridden) : UserSecretsMaskedValue
{
    public string Key { get; } = key;
    public string Value { get; } = value;
    public string FilePath { get; } = filePath;
    public string FileName => System.IO.Path.GetFileName(FilePath);
    /// <summary>Why the value looks like a secret (naming no part of it); null when it does not.</summary>
    public string? Reason { get; } = reason;
    public bool LooksSecret => Reason is not null;
    public bool IsOverridden { get; } = isOverridden;
    public override bool IsMasked => LooksSecret;
    public string Detail => IsOverridden ? $"{FileName}, overridden by a secret" : FileName;
}
