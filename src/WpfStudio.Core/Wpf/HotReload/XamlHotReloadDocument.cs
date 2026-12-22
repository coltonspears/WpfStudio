namespace WpfStudio.Core.Wpf.HotReload;

/// <summary>
/// One XAML file of a running application, anchored to the text the application was built from. Each <see cref="Update"/> compares the
/// editor's text with that launch text, so the restart reasons always describe what the running application does not show yet, and an
/// edit that is undone stops asking for a restart. The live changes are what differs from what was last applied: a value the running
/// application rejected is not marked applied, so the next edit tries it afresh. Live changes name launch-text elements, which is what
/// the running application's source hints point to (see <see cref="FindElement"/>). Not thread-safe: one owner calls it.
/// </summary>
public sealed class XamlHotReloadDocument
{
    private readonly XamlHotReloadTree? _launch;
    private readonly string _launchStatus;
    // What the running application has been given beyond its launch values, by launch element and property.
    private readonly Dictionary<(int Element, string Property), XamlValue> _applied = [];
    private Dictionary<int, int>? _starts;

    public XamlHotReloadDocument(string launchText)
    {
        _launch = XamlHotReloadTree.TryParse(launchText, out var status);
        _launchStatus = _launch is null ? "The file did not parse when the application was built: " + status : "";
    }

    /// <summary>False when the launch text itself did not parse, so no running element can be mapped to it.</summary>
    public bool CanMap => _launch is not null;

    /// <summary>The number of properties the running application holds a hot-reloaded value for.</summary>
    public int AppliedCount => _applied.Count;

    public XamlHotReloadResult Update(string text)
    {
        if (_launch is null) return XamlHotReloadResult.NotReady(_launchStatus);
        var after = XamlHotReloadTree.TryParse(text, out var status);
        if (after is null) return XamlHotReloadResult.NotReady(status, _launch.Work);
        var match = XamlHotReloadDiff.Match(_launch, after);
        var changes = new List<XamlLiveChange>();
        foreach (var (launch, current) in match.Pairs)
        {
            if (current.IsPropertyElement) continue;
            if (launch.Text != current.Text) match.Restart(current, $"The text inside <{current.LocalName}> changed");
            var properties = launch.Properties.Keys.Union(current.Properties.Keys);
            foreach (var property in properties)
            {
                match.Work++;
                bool had = launch.Properties.TryGetValue(property, out var original), has = current.Properties.TryGetValue(property, out var desired);
                bool applied = _applied.TryGetValue((launch.Index, property), out var given);
                if (had == has && original == desired)
                {
                    // Back to the launch value: undo what was applied.
                    if (applied) changes.Add(Change(launch, current, property, XamlLiveChangeKind.Reset, null));
                    continue;
                }
                if (match.RestartReason(launch, current, property, had ? original : null, has ? desired : null) is { } reason)
                {
                    match.Restart(current, reason);
                    continue;
                }
                if (!has)
                {
                    // Taking away a value the application started with would need the property's own default, which only a restart restores
                    // faithfully; a value only hot reload gave is simply taken back.
                    match.Restart(current, $"Removing {property} from <{current.LocalName}> takes effect after a restart");
                    continue;
                }
                if (applied && given == desired) continue;
                changes.Add(Change(launch, current, property, desired.Kind == XamlValueKind.Null ? XamlLiveChangeKind.SetNull : XamlLiveChangeKind.Set,
                    desired.Kind == XamlValueKind.Literal ? desired.Text : null));
            }
            // A property only hot reload gave, and now removed from the text, is not in either set above.
            foreach (var ((element, property), _) in _applied)
                if (element == launch.Index && !launch.Properties.ContainsKey(property) && !current.Properties.ContainsKey(property))
                    changes.Add(Change(launch, current, property, XamlLiveChangeKind.Reset, null));
        }
        return new(changes.Count > 0 ? XamlHotReloadState.Ready : XamlHotReloadState.NoChanges, changes, match.Reasons, match.Work + after.Work);

        XamlLiveChange Change(XamlHotReloadNode launch, XamlHotReloadNode current, string property, XamlLiveChangeKind kind, string? value)
        {
            var (line, column) = after.Position(current.Start);
            return new(launch.Index, current.LocalName, current.Identity ?? launch.Identity, property, kind, value, line, column);
        }
    }

    /// <summary>Records that the running application now holds a change; until then the next update offers it again.</summary>
    public void MarkApplied(XamlLiveChange change)
    {
        var key = (change.Element, change.Property);
        switch (change.Kind)
        {
            case XamlLiveChangeKind.Reset:
                _applied.Remove(key);
                break;
            case XamlLiveChangeKind.SetNull:
                _applied[key] = new(XamlValueKind.Null, "");
                break;
            case XamlLiveChangeKind.Set:
                _applied[key] = new(XamlValueKind.Literal, change.Value ?? "");
                break;
        }
    }

    /// <summary>
    /// The launch-text element a running object's source hint points to, or null. WPF reports the element's start, or the start of its name;
    /// the type must still match (or, for the root, its <c>x:Class</c>), and so must the name when the object has one.
    /// </summary>
    public int? FindElement(int line, int column, string runtimeType, string? runtimeName)
    {
        if (_launch is null || string.IsNullOrEmpty(runtimeType)) return null;
        int offset = _launch.Offset(line, column);
        if (offset < 0) return null;
        _starts ??= _launch.Nodes.ToDictionary(node => node.Start, node => node.Index);
        if (!_starts.TryGetValue(offset, out int index) && !_starts.TryGetValue(offset - 1, out index)) return null;
        var node = _launch.Nodes[index];
        if (node.IsPropertyElement) return null;
        string localType = runtimeType[(Math.Max(runtimeType.LastIndexOf('.'), runtimeType.LastIndexOf('+')) + 1)..];
        if (localType != node.LocalName && !(node.Parent is null && node.ClassName == runtimeType)) return null;
        if (!string.IsNullOrEmpty(runtimeName) && node.Identity != runtimeName) return null;
        return index;
    }
}
