using System.Collections.ObjectModel;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Views;

namespace WpfStudio.Extensions.Host.Editing.Languages.Signatures;

/// <summary>
/// The parameters of a call that an extension shows while it is typed.
/// </summary>
internal sealed class SignatureSession : GuestSession, ISignatureHelpSession
{
    private readonly ObservableCollection<ISignature> _signatures = [];
    private bool _isStarted;

    /// <summary>
    /// Makes a session that doesn't show yet.
    /// </summary>
    /// <param name="view">The editor.</param>
    /// <param name="trigger">The place that it is about.</param>
    /// <param name="services">What it takes.</param>
    public SignatureSession(EditorView view, ITrackingPoint trigger, SessionServices services)
        : base(view, trigger, services) => Signatures = new ReadOnlyObservableCollection<ISignature>(_signatures);

    /// <inheritdoc/>
    public event EventHandler<SelectedSignatureChangedEventArgs>? SelectedSignatureChanged;

    /// <inheritdoc/>
    public ReadOnlyObservableCollection<ISignature> Signatures { get; }

    /// <inheritdoc/>
    public ISignature? SelectedSignature
    {
        get;
        set
        {
            if (ReferenceEquals(field, value))
            {
                return;
            }

            var before = field;
            field = value;
            Services.Guard.RaiseEvent(this, SelectedSignatureChanged, new SelectedSignatureChangedEventArgs(before, value));
        }
    }

    private IReadOnlyList<ISignatureHelpSource> Sources => View.TextBuffer.Properties.GetOrCreateSingletonProperty(typeof(SignatureSession), MakeSources);

    /// <inheritdoc/>
    public override void Start()
    {
        if (_isStarted || IsDismissed)
        {
            return;
        }

        _isStarted = true;
        Collect();
        if (_signatures.Count == 0)
        {
            Dismiss();

            return;
        }

        Show(() => new SignaturePresenter(this));
        View.Caret.PositionChanged += OnCaretMoved;
    }

    /// <inheritdoc/>
    public override void Recalculate()
    {
        Collect();
        if (_signatures.Count == 0)
        {
            Dismiss();

            return;
        }

        TellRecalculated();
    }

    /// <inheritdoc/>
    public override bool Match()
    {
        var best = Sources
            .Select(source => Services.Guard.CallExtensionPoint(source, () => source.GetBestMatch(this), null))
            .FirstOrDefault(signature => signature is not null);
        if (best is not null)
        {
            SelectedSignature = best;
        }

        return best is not null;
    }

    /// <inheritdoc/>
    public override void Dismiss()
    {
        View.Caret.PositionChanged -= OnCaretMoved;
        base.Dismiss();
    }

    private IReadOnlyList<ISignatureHelpSource> MakeSources() =>
    [
        .. Orderer.Order(Services.Languages.Signatures)
            .Where(provider => provider.Metadata.Fits(View))
            .Select(provider => Services.Guard.InstantiateExtension(this, provider, maker => maker?.TryCreateSignatureHelpSource(View.TextBuffer)))
            .OfType<ISignatureHelpSource>()
    ];

    private void Collect()
    {
        List<ISignature> found = [];
        foreach (var source in Sources)
        {
            Services.Guard.CallExtensionPoint(source, () => source.AugmentSignatureHelpSession(this, found));
        }

        _signatures.Clear();
        foreach (var signature in found)
        {
            _signatures.Add(signature);
        }

        if (!Match())
        {
            SelectedSignature = _signatures.FirstOrDefault();
        }
    }

    private void OnCaretMoved(object? sender, CaretPositionChangedEventArgs e)
    {
        var caret = e.NewPosition.BufferPosition.Position;
        if (SelectedSignature?.ApplicableToSpan?.GetSpan(View.TextSnapshot) is { } span && (caret < span.Start.Position || caret > span.End.Position))
        {
            Dismiss();
        }
    }
}
