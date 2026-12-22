using System.Text;
using WpfStudio.Contracts;
using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

internal sealed partial class XamlCleanupAnalyzer
{
    private readonly HashSet<XamlCleanupDocument> _unmerged = [];
    /// <summary>Dictionaries no Source resolves to but something names, such as theme files code swaps in.</summary>
    private readonly HashSet<XamlCleanupDocument> _loadedByName = [];
    private Dictionary<XamlCleanupDocument, List<(XamlCleanupDictionary Scope, int Index)>>? _mergedInto;

    // ------------------------------------------------------------------ Will fail at run time

    /// <summary>
    /// A StaticResource use nothing it can reach declares. The existing project check leaves these alone: its resource lookup
    /// stops at a forward reference or a later merge without saying anything, so the cases reported here are new. Uses whose
    /// lookup passes through something this analysis cannot read are not reported at all.
    /// </summary>
    private void ReportFailure(XamlCleanupReference reference, Search local, bool uncertain, bool foundInApplication)
    {
        // The application's resources serve a merged dictionary's lookup only once the dictionary is part of them.
        if (foundInApplication && !reference.Document.IsDictionaryFile) return;
        var document = reference.Document;
        if (!document.WellFormed || XamlSchemaService.IgnoredElement(reference.Element) || local.Uncertain) return;
        var key = reference.Key;
        // Code can add a resource at run time: Resources["Accent"] = ….
        if (_input.CSharp.MentionsKey(key)) return;
        int declared = _keyCounts.GetValueOrDefault(key);
        const string fix = "Move the declaration above this use, or use DynamicResource.";
        if (local.Forward.Count > 0)
        {
            if (foundInApplication) return;
            if (declared != local.Forward.Distinct().Count()) return;
            var first = local.Forward.OrderBy(declaration => declaration.Element.Start).First();
            int line = document.Position(first.Element.Start).Line;
            bool certain = !uncertain && !reference.IsDeferred && !document.IsDictionaryFile && _incomplete is null;
            var reason = certain
                ? $"'{Short(key)}' is declared further down, at line {line}. WPF looks this StaticResource up when this line loads, before that declaration exists."
                : reference.IsDeferred || document.IsDictionaryFile
                    ? $"'{Short(key)}' is declared further down, at line {line}. WPF does not support a StaticResource that refers to a key declared later; inside a template or a resource it fails or works depending on when the value loads."
                    : $"'{Short(key)}' is declared further down, at line {line}, and nowhere else this file can reach. An application outside this solution could still provide it.";
            Add(document, XamlCleanupKinds.WillFail, certain ? Certain : Likely, key, reference.Position, reference.Length, certain ? reason : WithLimits(reason), fix,
                related: first.Document, relatedOffset: first.Element.Start);
            return;
        }
        if (document.IsDictionaryFile && declared > 0 && MergedLater(reference, declared) is { } later)
        {
            Add(document, XamlCleanupKinds.WillFail, Likely, key, reference.Position, reference.Length,
                WithLimits($"'{Short(key)}' is declared only in {FileName(later.Declaring)}, which {later.Scope.Describe()} merges after {FileName(document)}. Whether this lookup succeeds depends on when WPF loads the value."),
                $"Merge {FileName(later.Declaring)} before {FileName(document)}, or use DynamicResource.", related: later.Declaring, relatedOffset: later.Offset);
            return;
        }
        if (declared == 0 && !foundInApplication && !uncertain && !_unresolvedSourceAnywhere)
            Add(document, XamlCleanupKinds.WillFail, Likely, key, reference.Position, reference.Length,
                WithLimits($"No XAML in this solution declares '{Short(key)}'. A theme or library outside the solution, or code, could still add it."),
                "Declare the resource where this file can reach it, or correct the key.");
    }

    /// <summary>The sibling dictionary a merged dictionary's use is declared in, when every declaration of the key is in dictionaries merged after it.</summary>
    private (XamlCleanupDictionary Scope, XamlCleanupDocument Declaring, int Offset)? MergedLater(XamlCleanupReference reference, int declared)
    {
        if (_mergedInto is null)
        {
            _mergedInto = [];
            foreach (var scope in _documents.SelectMany(document => document.Dictionaries.Values).Distinct())
                for (int i = 0; i < scope.Merged.Count; i++)
                    if (scope.Merged[i].SourceDocument is { } merged)
                        (_mergedInto.TryGetValue(merged, out var list) ? list : _mergedInto[merged] = []).Add((scope, i));
        }
        if (!_mergedInto.TryGetValue(reference.Document, out var places)) return null;
        foreach (var (scope, index) in places)
        {
            var before = new Search();
            if (scope.ByKey.ContainsKey(reference.Key)) continue;
            bool earlier = false;
            for (int i = 0; i < index && !earlier; i++) earlier = Find(scope.Merged[i], reference.Key, null, 0, before);
            if (earlier || before.Uncertain) continue;
            var after = new List<XamlCleanupDeclaration>();
            bool uncertain = false;
            for (int i = index + 1; i < scope.Merged.Count; i++)
            {
                var flattened = Flatten(scope.Merged[i]);
                uncertain |= flattened.Uncertain;
                after.AddRange(flattened.Declarations.Where(declaration => declaration.Key == reference.Key));
            }
            if (uncertain || after.Count == 0 || after.Distinct().Count() != declared) continue;
            return (scope, after[0].Document, after[0].Element.Start);
        }
        return null;
    }

    // ------------------------------------------------------------------ Unused

    private void ReportUnmergedDictionaries()
    {
        foreach (var document in _documents.Where(document => document.IsDictionaryFile && document.WellFormed && !document.IsTheme && !document.IsApplication))
        {
            _token.ThrowIfCancellationRequested();
            if (_sourceTargets.Contains(document) || document.Root!.Attribute(Language, "Class") is not null) continue;
            var name = FileName(document);
            bool namesItself = document.Elements.SelectMany(element => element.Attributes).Any(attribute => FileWords(attribute.Value.Text).Contains(name, StringComparer.OrdinalIgnoreCase));
            if (_fileWords.GetValueOrDefault(name) > (namesItself ? 1 : 0) || _input.CSharp.MentionsFile(name))
            {
                _loadedByName.Add(document);
                continue;
            }
            _unmerged.Add(document);
            var root = document.Root!;
            Add(document, XamlCleanupKinds.UnmergedDictionary, Likely, name, root.NameStart, root.NameLength,
                WithLimits($"Nothing merges this dictionary: no Source in the solution resolves to it, and no XAML or C# names {name}. Code that builds the path at run time could still load it."),
                "Merge it where its resources are needed, or delete the file.");
        }
    }

    private void ReportUnusedResources()
    {
        foreach (var document in _documents.Where(document => document.WellFormed && !_unmerged.Contains(document)))
        {
            _token.ThrowIfCancellationRequested();
            var outside = OnlyOutsideConsumers(document);
            foreach (var dictionary in document.Dictionaries.Values.Distinct())
                foreach (var declaration in dictionary.Entries)
                {
                    if (_used.Contains(declaration) || _usedEverywhere.Contains(declaration.Key) || _input.CSharp.MentionsKey(declaration.Key)) continue;
                    var reasons = new List<string>();
                    if (outside) reasons.Add("its library is referenced by no project in this solution, so it may be used by consumers outside it");
                    if (document.IsTheme) reasons.Add("controls can look theme resources up by key from code this analysis cannot see");
                    if (_loadedByName.Contains(document)) reasons.Add($"{FileName(document)} is loaded by a path this analysis does not follow");
                    if (_incomplete is not null) reasons.Add(_incomplete);
                    var type = declaration.Element.LocalName;
                    var reason = $"Nothing uses this {type}: no StaticResource or DynamicResource in the solution's XAML reaches it, and no C# names '{Short(declaration.Key)}'.";
                    if (reasons.Count > 0) reason += " Not certain: " + string.Join("; ", reasons) + ".";
                    var key = declaration.Element.Attribute(Language, "Key")!;
                    // Only what the analysis saw every possible use of is offered for removal.
                    Add(document, XamlCleanupKinds.UnusedResource, reasons.Count == 0 ? Certain : Likely, declaration.Key, key.ValueStart, key.ValueEnd - key.ValueStart,
                        reason, reasons.Count == 0 ? "Remove it." : "Check the reasons above before removing it by hand.",
                        reasons.Count == 0 ? XamlCleanupRemovals.Element(document.Text, declaration.Element) : null);
                }
        }
    }

    private bool OnlyOutsideConsumers(XamlCleanupDocument document) =>
        document.Source.Projects.Count > 0 && document.Source.Projects.All(owner => _projects.TryGetValue(owner, out var project) && !project.IsExecutable
            && !_projects.Values.Any(other => other.References.Contains(owner, StringComparer.OrdinalIgnoreCase)));

    // ------------------------------------------------------------------ Duplicates

    private sealed record Flattened(List<XamlCleanupDeclaration> Declarations, bool Uncertain);
    private readonly Dictionary<XamlCleanupDictionary, Flattened> _flattened = [];

    /// <summary>Every declaration a dictionary makes visible, in the order WPF finds them: its own, then merged ones from the last.</summary>
    private Flattened Flatten(XamlCleanupDictionary dictionary)
    {
        if (_flattened.TryGetValue(dictionary, out var known)) return known;
        // A cycle reads as empty while it is being flattened.
        _flattened[dictionary] = new([], true);
        var declarations = new List<XamlCleanupDeclaration>();
        bool uncertain = dictionary.Uncertain;
        if (dictionary.Source is not null)
        {
            if (dictionary.SourceTarget is { } target)
            {
                var inner = Flatten(target);
                declarations.AddRange(inner.Declarations);
                uncertain |= inner.Uncertain;
            }
        }
        else
        {
            declarations.AddRange(dictionary.Entries);
            for (int i = dictionary.Merged.Count - 1; i >= 0; i--)
            {
                var inner = Flatten(dictionary.Merged[i]);
                declarations.AddRange(inner.Declarations);
                uncertain |= inner.Uncertain;
            }
        }
        return _flattened[dictionary] = new(declarations, uncertain);
    }

    private void ReportDuplicates()
    {
        var roots = _documents.Where(document => document.WellFormed).SelectMany(document => document.Dictionaries.Values).Distinct()
            .Where(dictionary => !dictionary.IsMergedChild).ToArray();
        // Where lookups start: a merged file is entered through the dictionaries that merge it, not on its own.
        var reachers = new Dictionary<XamlCleanupDeclaration, List<XamlCleanupDictionary>>();
        foreach (var root in roots.Where(root => !(ReferenceEquals(root, root.Document.RootDictionary) && _sourceTargets.Contains(root.Document))))
            foreach (var declaration in Flatten(root).Declarations.Distinct())
                (reachers.TryGetValue(declaration, out var list) ? list : reachers[declaration] = []).Add(root);
        var reported = new HashSet<XamlCleanupDeclaration>();
        var normalized = new Dictionary<XamlCleanupDeclaration, string>();
        string Normal(XamlCleanupDeclaration declaration) => normalized.TryGetValue(declaration, out var text) ? text
            : normalized[declaration] = Normalize(declaration.Document.Text[declaration.Element.Start..declaration.Element.End]);
        var hidden = new List<(XamlCleanupDeclaration Loser, XamlCleanupDeclaration Winner, XamlCleanupDictionary Root, bool Identical)>();
        foreach (var root in roots)
        {
            _token.ThrowIfCancellationRequested();
            foreach (var group in Flatten(root).Declarations.GroupBy(declaration => declaration.Key, StringComparer.Ordinal))
            {
                // One per dictionary: two in the same dictionary do not compile, which the build and the Issues list already say.
                var distinct = group.GroupBy(declaration => declaration.Dictionary).Select(same => same.First()).ToArray();
                if (distinct.Length < 2) continue;
                var winner = distinct[0];
                foreach (var loser in distinct.Skip(1))
                    if (loser.Document.WellFormed && reported.Add(loser)) hidden.Add((loser, winner, root, Normal(loser) == Normal(winner)));
            }
        }
        // Removing a hidden copy is only safe when every dictionary that can see it still sees an identical one. Removals are
        // offered together, so one copy may only be offered once the copies already offered are counted as gone: two scopes that
        // merge the same dictionaries in opposite orders each hide a different copy, and removing both would leave neither.
        // Its own file's lookups find a copy first, so a use there also keeps it.
        var offered = new HashSet<XamlCleanupDeclaration>();
        bool StillSeen(XamlCleanupDeclaration removed) => reachers.GetValueOrDefault(removed, []).All(scope => Flatten(scope).Declarations
            .Any(other => !offered.Contains(other) && other.Key == removed.Key && Normal(other) == Normal(removed)));
        foreach (var (loser, winner, root, identical) in hidden)
        {
            // What can reach this copy without passing through the scopes seen here: the hiding is then not proven everywhere.
            var blind = new List<string>();
            if (_incomplete is not null) blind.Add(_incomplete);
            if (_input.CSharp.MentionsKey(loser.Key) || _usedEverywhere.Contains(loser.Key)) blind.Add($"'{Short(loser.Key)}' is also looked up by C# or from markup this analysis cannot place");
            if (_loadedByName.Contains(loser.Document) || _input.CSharp.MentionsFile(FileName(loser.Document)))
                blind.Add($"{FileName(loser.Document)} is loaded by a path this analysis does not follow");
            if (OnlyOutsideConsumers(loser.Document)) blind.Add("its library is referenced by no project in this solution, so consumers outside it may merge it alone");
            if (loser.Document.IsTheme) blind.Add("controls can look theme resources up from code this analysis cannot see");
            bool removable = false;
            if (identical && blind.Count == 0 && !_references.Any(reference => ReferenceEquals(reference.Document, loser.Document) && reference.Key == loser.Key))
            {
                offered.Add(loser);
                removable = offered.Where(removed => removed.Key == loser.Key).All(StillSeen);
                if (!removable) offered.Remove(loser);
            }
            var where = winner.Document.Position(winner.Element.Start).Line;
            var reason = $"'{Short(loser.Key)}' is also declared in {FileName(winner.Document)} at line {where}; in {root.Describe()} that one wins, so this one is hidden there.";
            if (identical) reason += " Identical: one can go.";
            if (blind.Count > 0) reason += " Not certain: " + string.Join("; ", blind) + ".";
            var key = loser.Element.Attribute(Language, "Key")!;
            Add(loser.Document, XamlCleanupKinds.DuplicateKey, blind.Count == 0 ? Certain : Likely, loser.Key, key.ValueStart, key.ValueEnd - key.ValueStart, reason,
                identical ? removable ? "Remove this copy." : blind.Count > 0 ? "Check the reasons above before removing a copy by hand." : "Remove one copy; another copy is needed where a dictionary is merged on its own or in another order, so check where both are merged." : "Rename one if both are meant to be used, or remove the hidden one.",
                removable ? XamlCleanupRemovals.Element(loser.Document.Text, loser.Element) : null, winner.Document, winner.Element.Start, identical);
        }
    }

    /// <summary>
    /// Markup with only its layout taken out: whitespace between attributes collapses and whitespace-only text between tags goes,
    /// while attribute values, text content and CDATA keep every character, so "Hello  world" and "Hello world" stay different.
    /// </summary>
    private static string Normalize(string markup)
    {
        var text = new StringBuilder(markup.Length);
        bool inTag = false, space = false;
        char quote = '\0';
        for (int i = 0; i < markup.Length; i++)
        {
            char c = markup[i];
            if (quote != '\0')
            {
                text.Append(c);
                if (c == quote) quote = '\0';
            }
            else if (inTag)
            {
                if (char.IsWhiteSpace(c))
                {
                    space = true;
                    continue;
                }
                if (space && text[^1] is not ('<' or '=') && c is not ('/' or '>' or '=')) text.Append(' ');
                space = false;
                text.Append(c);
                if (c is '"' or '\'') quote = c;
                else if (c == '>') inTag = false;
            }
            else if (markup.AsSpan(i).StartsWith("<![CDATA[", StringComparison.Ordinal))
            {
                int end = markup.IndexOf("]]>", i, StringComparison.Ordinal);
                end = end < 0 ? markup.Length : end + 3;
                text.Append(markup, i, end - i);
                i = end - 1;
            }
            else if (c == '<')
            {
                inTag = true;
                space = false;
                text.Append(c);
            }
            else
            {
                int end = markup.IndexOf('<', i);
                if (end < 0) end = markup.Length;
                if (!markup.AsSpan(i, end - i).IsWhiteSpace()) text.Append(markup, i, end - i);
                i = end - 1;
            }
        }
        return text.ToString();
    }

    // ------------------------------------------------------------------ Names and aliases

    private void ReportUnusedNames()
    {
        foreach (var document in _documents.Where(document => document.WellFormed))
        {
            _token.ThrowIfCancellationRequested();
            foreach (var element in document.Elements)
                foreach (var attribute in element.Attributes.Where(IsNameAttribute))
                {
                    var name = attribute.Value.Text;
                    if (name.Length == 0 || name.Contains('{') || name.StartsWith("PART_", StringComparison.Ordinal) || XamlSchemaService.IgnoredElement(element)) continue;
                    // A control from another assembly can look its template parts up by any name, with code this analysis never sees.
                    if (InControlTemplate(element)) continue;
                    if (_nameWords.Contains(name) || _input.CSharp.MentionsName(name)) continue;
                    Add(document, XamlCleanupKinds.UnusedName, Likely, name, attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart,
                        WithLimits($"Nothing in the solution's XAML or C# refers to '{Short(name)}'. UI automation, tests or reflection may still find the element by this name."),
                        _incomplete is null ? "Remove the name." : "Check the reasons above before removing the name by hand.", _incomplete is null ? XamlCleanupRemovals.Attribute(document.Text, attribute) : null);
                }
        }
    }

    private static bool InControlTemplate(Element element)
    {
        for (var current = element.Parent; current is not null; current = current.Parent)
            if (current.LocalName == "ControlTemplate") return true;
        return false;
    }

    private void ReportUnusedNamespaces()
    {
        foreach (var document in _documents.Where(document => document.WellFormed))
        {
            _token.ThrowIfCancellationRequested();
            foreach (var finding in XamlNamespaceAliases.Inspect(document.Elements, document.Text, _token))
            {
                var attribute = document.Elements.SelectMany(element => element.Attributes).FirstOrDefault(candidate => candidate.NameStart == finding.Start);
                if (attribute is null) continue;
                var alias = attribute.Name["xmlns:".Length..];
                Add(document, XamlCleanupKinds.UnusedNamespace, Certain, alias, finding.Start, finding.Length,
                    $"The alias '{alias}' is declared but nothing in this file uses it.", "Remove the declaration.", XamlCleanupRemovals.Attribute(document.Text, attribute));
            }
        }
    }
}
