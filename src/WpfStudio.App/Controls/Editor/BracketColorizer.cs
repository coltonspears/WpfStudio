using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using WpfStudio.App.Services;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;

namespace WpfStudio.App.Controls.Editor;

/// <summary>
/// Colours each pair of brackets by how deep it is nested, and knows the partner of each for the guides. The pairs are looked for
/// again when typing pauses; until then the colours found before move with the text.
/// </summary>
internal sealed class BracketColorizer : DocumentColorizingTransformer
{
    private const int MaximumCharacters = 2_000_000;
    // A file up to this size is read in well under a millisecond, which is less than moving the work to another thread costs.
    private const int ReadAtOnce = 60_000;
    private static readonly string[] Levels = ["BracketLevel1Brush", "BracketLevel2Brush", "BracketLevel3Brush"];
    private readonly EditorSurface _owner;
    private readonly DispatcherTimer _timer;
    private readonly ShiftingRanges<int> _levels = new();
    // The partners as they were found, by offset. Null once an edit has moved the text under them.
    private Dictionary<int, int>? _partners;
    private bool _wasColoured = true;

    public BracketColorizer(EditorSurface owner)
    {
        _owner = owner;
        _timer = new(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => Update(), owner.Dispatcher) { IsEnabled = false };
    }

    /// <summary>The pairs were looked for again, so what was drawn from the old ones may be wrong.</summary>
    public event Action? Found;

    /// <summary>Whether the pairs are those of the text as it is now.</summary>
    public bool IsCurrent => _partners is not null;

    private EditorPreferences? Preferences => _owner.ViewModel?.Preferences;
    private bool IsColoured => Preferences?.ColourBracketPairs != false;

    /// <summary>Draws the text again when the setting has changed.</summary>
    public void ApplyPreferences()
    {
        if (_wasColoured == IsColoured) return;
        _wasColoured = IsColoured;
        _owner.TextArea.TextView.Redraw();
    }

    public int? PartnerOf(int offset) => _partners is { } partners && partners.TryGetValue(offset, out var partner) ? partner : null;

    public void Clear()
    {
        _timer.Stop();
        _levels.Clear();
        _partners = null;
    }

    public void Shift(int offset, int removed, int inserted)
    {
        _levels.Shift(offset, removed, inserted);
        _partners = null;
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Looks for the pairs of the text as it is now: at once for most files, on another thread for a large one.</summary>
    public void Update()
    {
        _timer.Stop();
        if (_owner.ViewModel is not { } vm) return;
        if (!BracketPairs.Supports(vm.State.Extension) || _owner.Document.TextLength > MaximumCharacters)
        {
            Clear();
            return;
        }
        var csharp = vm.State.Extension == ".cs";
        if (_owner.Document.TextLength <= ReadAtOnce) Take(BracketPairs.Find(_owner.Text, csharp));
        else UpdateAsync(_owner.Document, _owner.Text, csharp).Forget(vm.ReportFault);
    }

    private async Task UpdateAsync(TextDocument document, string text, bool csharp)
    {
        var version = document.Version;
        var pairs = await Task.Run(() => BracketPairs.Find(text, csharp));
        // An edit since then has started the timer again; a change of tab has cleared this.
        if (ReferenceEquals(document, _owner.Document) && document.Version.CompareAge(version) == 0) Take(pairs);
    }

    private void Take(IReadOnlyList<PairedBracket> pairs)
    {
        var changed = _levels.Count != pairs.Count;
        for (var index = 0; index < pairs.Count && !changed; index++)
        {
            changed = _levels[index].Start != pairs[index].Offset || _levels[index].Value != pairs[index].Level;
        }
        _partners = new(pairs.Count);
        foreach (var pair in pairs) _partners[pair.Offset] = pair.Partner;
        if (changed)
        {
            _levels.Set(pairs.Select(pair => (pair.Offset, 1, pair.Level)));
            if (IsColoured) _owner.TextArea.TextView.Redraw();
        }
        Found?.Invoke();
    }

    protected override void ColorizeLine(DocumentLine line)
    {
        if (_levels.Count == 0 || !IsColoured) return;
        for (var index = _levels.FirstStartingAt(line.Offset); index < _levels.Count && _levels[index].Start < line.EndOffset; index++)
        {
            var (start, _, level) = _levels[index];
            if (_owner.TryFindResource(Levels[level % Levels.Length]) is Brush brush)
                ChangeLinePart(start, start + 1, element => element.TextRunProperties.SetForegroundBrush(brush));
        }
    }
}

/// <summary>Makes TODO, HACK and the other words the Task List looks for stand out in a comment.</summary>
internal sealed class TaskWordColorizer(EditorSurface owner) : DocumentColorizingTransformer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        if (line.Length == 0 || owner.ViewModel is not { } vm || !TaskComments.Supports(vm.State.Path)) return;
        var text = CurrentContext.GetText(line.Offset, line.Length);
        foreach (var task in TaskComments.Find(vm.State.Path, text.Text.Substring(text.Offset, text.Count)))
        {
            var start = line.Offset + task.Column - 1;
            var key = task.IsHighPriority ? "DangerBrush" : "WarningBrush";
            if (owner.TryFindResource(key) is not Brush brush) continue;
            ChangeLinePart(start, start + task.Token.Length, element =>
            {
                element.TextRunProperties.SetForegroundBrush(brush);
                var face = element.TextRunProperties.Typeface;
                element.TextRunProperties.SetTypeface(new(face.FontFamily, face.Style, FontWeights.SemiBold, face.Stretch));
            });
        }
    }
}
