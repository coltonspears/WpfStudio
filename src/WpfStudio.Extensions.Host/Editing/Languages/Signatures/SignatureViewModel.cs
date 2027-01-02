using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.VisualStudio.Language.Intellisense;

namespace WpfStudio.Extensions.Host.Editing.Languages.Signatures;

/// <summary>
/// The parameters of a call that an extension shows.
/// </summary>
internal sealed partial class SignatureViewModel : ObservableObject
{
    private readonly ISignatureHelpSession _session;
    private ISignature? _shown;

    /// <summary>
    /// Shows a call.
    /// </summary>
    /// <param name="session">The call.</param>
    public SignatureViewModel(ISignatureHelpSession session)
    {
        _session = session;
        session.SelectedSignatureChanged += (_, _) => Read();
        session.Recalculated += (_, _) => Read();
        session.Dismissed += (_, _) => Watch(null);
        Read();
    }

    /// <summary>
    /// Which of several ways to write the call shows. Empty when there is only one.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCount))]
    public partial string Count { get; private set; } = "";

    /// <summary>
    /// Whether there are several ways to write the call.
    /// </summary>
    public bool HasCount => Count.Length > 0;

    /// <summary>
    /// The call up to the parameter that is being typed.
    /// </summary>
    [ObservableProperty]
    public partial string Before { get; private set; } = "";

    /// <summary>
    /// The parameter that is being typed.
    /// </summary>
    [ObservableProperty]
    public partial string Current { get; private set; } = "";

    /// <summary>
    /// The rest of the call.
    /// </summary>
    [ObservableProperty]
    public partial string After { get; private set; } = "";

    /// <summary>
    /// What the parameter is for, or else what the call does.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescription))]
    public partial string Description { get; private set; } = "";

    /// <summary>
    /// Whether anything is known about the parameter or the call.
    /// </summary>
    public bool HasDescription => Description.Length > 0;

    /// <summary>
    /// Shows another way to write the call.
    /// </summary>
    /// <param name="distance">How far it is from this one.</param>
    /// <returns>False when there is no other.</returns>
    public bool Move(int distance)
    {
        var all = _session.Signatures;
        if (all.Count < 2)
        {
            return false;
        }

        _session.SelectedSignature = all[(all.IndexOf(_session.SelectedSignature) + distance + all.Count) % all.Count];

        return true;
    }

    private void Read()
    {
        Watch(_session.SelectedSignature);
        if (_shown is not { } signature)
        {
            return;
        }

        var all = _session.Signatures;
        var text = signature.Content ?? "";
        var parameter = signature.CurrentParameter;
        var start = Math.Clamp(parameter?.Locus.Start ?? text.Length, 0, text.Length);
        var end = Math.Clamp(parameter?.Locus.End ?? text.Length, start, text.Length);
        Count = all.Count > 1 ? $"{all.IndexOf(signature) + 1} of {all.Count}" : "";
        Before = text[..start];
        Current = text[start..end];
        After = text[end..];
        Description = parameter?.Documentation is { Length: > 0 } about ? $"{parameter.Name}: {about}" : signature.Documentation ?? "";
    }

    private void Watch(ISignature? signature)
    {
        if (_shown is not null)
        {
            _shown.CurrentParameterChanged -= OnParameterChanged;
        }

        _shown = signature;
        if (signature is not null)
        {
            signature.CurrentParameterChanged += OnParameterChanged;
        }
    }

    private void OnParameterChanged(object? sender, CurrentParameterChangedEventArgs e) => Read();
}
