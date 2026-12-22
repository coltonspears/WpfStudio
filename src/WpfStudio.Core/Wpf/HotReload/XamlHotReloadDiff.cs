namespace WpfStudio.Core.Wpf.HotReload;

/// <summary>
/// Compares two versions of one XAML file and sorts the differences into those the running application can take live (a property value
/// added, changed or removed on an element present in both) and those that need a restart, each with a one-line reason.
/// Elements are matched by <c>x:Name</c> or <c>Name</c> wherever they are, and otherwise by their place among their siblings, aligned by
/// type and <c>x:Key</c>, so that an inserted sibling does not shift every later match. Text that does not parse, as it often does while
/// typing, gives <see cref="XamlHotReloadState.NotReady"/>, never an exception.
/// </summary>
public static class XamlHotReloadDiff
{
    /// <summary>The largest sibling run aligned exactly; a longer run of changed siblings is left unmatched, which reads as needing a restart.</summary>
    internal const long AlignmentLimit = 250_000;

    public static XamlHotReloadResult Compare(string oldText, string newText)
    {
        var before = XamlHotReloadTree.TryParse(oldText, out var oldStatus);
        if (before is null) return XamlHotReloadResult.NotReady("The previous text does not parse: " + oldStatus);
        var after = XamlHotReloadTree.TryParse(newText, out var status);
        if (after is null) return XamlHotReloadResult.NotReady(status);
        var match = Match(before, after);
        var changes = new List<XamlLiveChange>();
        foreach (var (old, current) in match.Pairs)
        {
            if (current.IsPropertyElement) continue;
            if (old.Text != current.Text) match.Restart(current, $"The text inside <{current.LocalName}> changed");
            foreach (var property in old.Properties.Keys.Union(current.Properties.Keys))
            {
                match.Work++;
                bool had = old.Properties.TryGetValue(property, out var was), has = current.Properties.TryGetValue(property, out var value);
                if (had && has && was == value) continue;
                if (match.RestartReason(old, current, property, had ? was : null, has ? value : null) is { } reason)
                {
                    match.Restart(current, reason);
                    continue;
                }
                var (line, column) = after.Position(current.Start);
                changes.Add(new(old.Index, current.LocalName, current.Identity, property,
                    !has ? XamlLiveChangeKind.Clear : value.Kind == XamlValueKind.Null ? XamlLiveChangeKind.SetNull : XamlLiveChangeKind.Set,
                    has && value.Kind == XamlValueKind.Literal ? value.Text : null, line, column));
            }
        }
        return new(changes.Count > 0 ? XamlHotReloadState.Ready : XamlHotReloadState.NoChanges, changes, match.Reasons, match.Work + before.Work + after.Work);
    }

    /// <summary>Pairs the elements of two parsed versions and records the structural changes, which always need a restart.</summary>
    internal static XamlHotReloadMatch Match(XamlHotReloadTree before, XamlHotReloadTree after)
    {
        var match = new XamlHotReloadMatch(before, after);
        if (before.Root.Name != after.Root.Name || before.Root.ClassName != after.Root.ClassName)
        {
            match.Restart(after.Root, "The root element changed");
            return match;
        }
        // Named elements first, wherever they are: a name is the strongest identity XAML has.
        var oldNames = UniqueNames(before);
        var newNames = UniqueNames(after);
        foreach (var (name, old) in oldNames)
            if (newNames.TryGetValue(name, out var current)) match.Link(old, current);
        match.Link(before.Root, after.Root);
        var reached = new bool[before.Nodes.Count];
        var pending = new Queue<(XamlHotReloadNode Old, XamlHotReloadNode New)>();
        pending.Enqueue((before.Root, after.Root));
        reached[before.Root.Index] = true;
        while (pending.Count > 0)
        {
            var (old, current) = pending.Dequeue();
            match.Pairs.Add((old, current));
            AlignChildren(match, old, current, reached, pending);
        }
        // A named element whose old parent went away was never reached: it is part of a removed subtree, so it counts as added in the new text.
        foreach (var old in before.Nodes)
            if (!reached[old.Index] && match.NewFor(old) is { } orphan) match.Unlink(old, orphan);
        foreach (var old in before.Nodes)
            if (match.NewFor(old) is null && old.Parent is { } parent && match.NewFor(parent) is { } owner)
                match.Restart(owner, $"<{old.LocalName}>{Named(old)} was removed");
        foreach (var current in after.Nodes)
            if (match.OldFor(current) is null && (current.Parent is null || match.OldFor(current.Parent) is not null))
                match.Restart(current, $"<{current.LocalName}>{Named(current)} was added");
        return match;
    }

    private static string Named(XamlHotReloadNode node) => node.Identity is { Length: > 0 } name ? $" \"{name}\"" : "";

    private static Dictionary<string, XamlHotReloadNode> UniqueNames(XamlHotReloadTree tree)
    {
        var names = new Dictionary<string, XamlHotReloadNode>(StringComparer.Ordinal);
        var repeated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in tree.Nodes)
        {
            if (node.Identity is not { Length: > 0 } identity || node.IsPropertyElement) continue;
            string key = node.Name + "\u0001" + identity;
            if (!names.TryAdd(key, node)) repeated.Add(key);
        }
        foreach (var key in repeated) names.Remove(key);
        return names;
    }

    private static void AlignChildren(XamlHotReloadMatch match, XamlHotReloadNode old, XamlHotReloadNode current, bool[] reached,
        Queue<(XamlHotReloadNode, XamlHotReloadNode)> pending)
    {
        var restOld = new List<XamlHotReloadNode>();
        int last = -1;
        foreach (var child in old.Children)
        {
            match.Work++;
            if (match.NewFor(child) is not { } linked)
            {
                restOld.Add(child);
                continue;
            }
            if (!ReferenceEquals(linked.Parent, current)) match.Restart(linked, $"<{linked.LocalName}>{Named(linked)} moved");
            else
            {
                int position = linked.SiblingIndex;
                if (position < last) match.Restart(linked, $"<{linked.LocalName}>{Named(linked)} moved");
                else last = position;
            }
            reached[child.Index] = true;
            pending.Enqueue((child, linked));
        }
        var restNew = current.Children.Where(child => match.OldFor(child) is null).ToList();
        foreach (var (left, right) in Align(match, restOld, restNew))
        {
            match.Link(left, right);
            reached[left.Index] = true;
            pending.Enqueue((left, right));
        }
    }

    /// <summary>
    /// Pairs two sibling runs: first the siblings that are exactly alike (type, key, values and text), which anchor the alignment, then,
    /// between the anchors, siblings of the same type and key. A sibling inserted among others of its type therefore does not shift the
    /// unchanged ones after it.
    /// </summary>
    private static List<(XamlHotReloadNode, XamlHotReloadNode)> Align(XamlHotReloadMatch match, List<XamlHotReloadNode> left, List<XamlHotReloadNode> right)
    {
        var pairs = new List<(XamlHotReloadNode, XamlHotReloadNode)>();
        int leftNext = 0, rightNext = 0;
        foreach (var (l, r) in Lcs(match, left, 0, left.Count, right, 0, right.Count, static node => node.StrongSignature))
        {
            foreach (var (gl, gr) in Lcs(match, left, leftNext, l, right, rightNext, r, static node => node.Signature)) pairs.Add((left[gl], right[gr]));
            pairs.Add((left[l], right[r]));
            leftNext = l + 1;
            rightNext = r + 1;
        }
        foreach (var (gl, gr) in Lcs(match, left, leftNext, left.Count, right, rightNext, right.Count, static node => node.Signature)) pairs.Add((left[gl], right[gr]));
        return pairs;
    }

    /// <summary>The longest common subsequence of two ranges by a key, after the shared ends are taken off, as index pairs in order.</summary>
    private static List<(int, int)> Lcs(XamlHotReloadMatch match, List<XamlHotReloadNode> left, int leftStart, int leftEnd,
        List<XamlHotReloadNode> right, int rightStart, int rightEnd, Func<XamlHotReloadNode, string> key)
    {
        var pairs = new List<(int, int)>();
        while (leftStart < leftEnd && rightStart < rightEnd && key(left[leftStart]) == key(right[rightStart]))
        {
            match.Work++;
            pairs.Add((leftStart++, rightStart++));
        }
        var tail = new List<(int, int)>();
        while (leftEnd > leftStart && rightEnd > rightStart && key(left[leftEnd - 1]) == key(right[rightEnd - 1]))
        {
            match.Work++;
            tail.Add((--leftEnd, --rightEnd));
        }
        int rows = leftEnd - leftStart, columns = rightEnd - rightStart;
        if (rows > 0 && columns > 0 && (long)rows * columns <= AlignmentLimit)
        {
            match.Work += (long)rows * columns;
            var lengths = new int[rows + 1, columns + 1];
            for (int i = rows - 1; i >= 0; i--)
                for (int j = columns - 1; j >= 0; j--)
                    lengths[i, j] = key(left[leftStart + i]) == key(right[rightStart + j]) ? lengths[i + 1, j + 1] + 1 : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            for (int i = 0, j = 0; i < rows && j < columns;)
            {
                if (key(left[leftStart + i]) == key(right[rightStart + j]))
                {
                    pairs.Add((leftStart + i, rightStart + j));
                    i++;
                    j++;
                }
                else if (lengths[i + 1, j] >= lengths[i, j + 1]) i++;
                else j++;
            }
        }
        for (int i = tail.Count - 1; i >= 0; i--) pairs.Add(tail[i]);
        return pairs;
    }
}

/// <summary>The pairing of two parsed versions, with the reasons collected so far for needing a restart.</summary>
internal sealed class XamlHotReloadMatch(XamlHotReloadTree before, XamlHotReloadTree after)
{
    private const int MaximumReasons = 50;
    private readonly XamlHotReloadNode?[] _newFor = new XamlHotReloadNode?[before.Nodes.Count];
    private readonly XamlHotReloadNode?[] _oldFor = new XamlHotReloadNode?[after.Nodes.Count];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    public List<(XamlHotReloadNode Old, XamlHotReloadNode New)> Pairs { get; } = [];
    public List<XamlRestartReason> Reasons { get; } = [];
    public long Work { get; set; }
    public XamlHotReloadTree Before => before;
    public XamlHotReloadTree After => after;

    public XamlHotReloadNode? NewFor(XamlHotReloadNode old) => _newFor[old.Index];
    public XamlHotReloadNode? OldFor(XamlHotReloadNode current) => _oldFor[current.Index];

    public void Link(XamlHotReloadNode old, XamlHotReloadNode current)
    {
        _newFor[old.Index] = current;
        _oldFor[current.Index] = old;
    }

    public void Unlink(XamlHotReloadNode old, XamlHotReloadNode current)
    {
        _newFor[old.Index] = null;
        _oldFor[current.Index] = null;
    }

    /// <summary>Records a reason once, placed in the new text, written as it is shown. Inside a template, style or resources, the whole context is the reason.</summary>
    public void Restart(XamlHotReloadNode at, string reason)
    {
        if (at.ContextRoot is { } context)
        {
            at = context;
            reason = $"A change inside {at.ContextDescription} (<{at.LocalName}>)";
        }
        if (Reasons.Count >= MaximumReasons || !_seen.Add(reason + "\u0001" + at.Start)) return;
        var (line, column) = after.Position(at.Start);
        Reasons.Add(new(reason, line, column));
    }

    /// <summary>
    /// Why a property's change between two values needs a restart, or null when it can be applied live (a literal, a null or a removal).
    /// A context's restriction is applied by <see cref="Restart"/>, so any change inside one is reported here as a reason.
    /// </summary>
    public string? RestartReason(XamlHotReloadNode old, XamlHotReloadNode current, string property, XamlValue? was, XamlValue? value)
    {
        string element = $"<{current.LocalName}>";
        if (current.ContextRoot is not null || old.ContextRoot is not null) return $"{property} on {element} changed";
        foreach (var side in new[] { was, value })
            switch (side?.Kind)
            {
                case XamlValueKind.Directive:
                    return $"{property} on {element} changed";
                case XamlValueKind.Event:
                    return $"The {property} event handler on {element} changed";
                case XamlValueKind.Complex:
                    return was?.Kind == value?.Kind ? null : $"{property} on {element} changed between an attribute and a property element";
            }
        if (value is { Kind: XamlValueKind.Markup } markup)
        {
            var (name, key) = XamlHotReloadTree.MarkupParts(markup.Text);
            bool resource = name is "StaticResource" or "DynamicResource";
            if (resource && key is not null && was is { Kind: XamlValueKind.Markup } previous && XamlHotReloadTree.MarkupParts(previous.Text) is var (previousName, previousKey)
                && previousName == name && previousKey is not null)
                return $"{property} on {element} now refers to the resource \"{key}\", which the running app cannot look up live";
            return $"{property} on {element} now uses {{{name}}}";
        }
        return null;
    }
}
