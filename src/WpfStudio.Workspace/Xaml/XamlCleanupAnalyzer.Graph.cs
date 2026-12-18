using static WpfStudio.Workspace.Xaml.XamlSyntax;

namespace WpfStudio.Workspace.Xaml;

/// <summary>
/// The cleanup analysis's resource graph on its own: the files' dictionaries linked through their Sources and applications, and the
/// StaticResource lookup over them. The repeated-values search asks it what a key means at a place, so that both agree on what is reachable.
/// </summary>
internal sealed partial class XamlCleanupAnalyzer
{
    /// <summary>Reads the files and links their dictionaries, without looking for uses.</summary>
    internal static XamlCleanupAnalyzer Link(XamlCleanupInput input, CancellationToken token)
    {
        var analyzer = new XamlCleanupAnalyzer(input, token);
        foreach (var project in input.Projects) analyzer._projects.TryAdd(project.Path, project);
        analyzer.Parse();
        foreach (var document in analyzer._documents) analyzer.BuildDictionaries(document);
        analyzer.LinkSources();
        return analyzer;
    }

    internal IReadOnlyList<XamlCleanupDocument> Documents => _documents;

    /// <summary>The declaration a StaticResource of <paramref name="key"/> written at <paramref name="position"/> finds: in the file, then in its applications.</summary>
    internal XamlCleanupDeclaration? ResolveStatic(XamlCleanupDocument document, Element element, int position, string key)
    {
        var local = FindInFile(new XamlCleanupReference(document, element, position, 1, key, false, IsDeferred(element)));
        if (local.Found is { } found) return found;
        foreach (var application in ApplicationsFor(document).Applications)
        {
            var search = new Search();
            if (Find(application, key, null, 0, search) && search.Found is { } declaration) return declaration;
        }
        return null;
    }

    /// <summary>The application resources of the applications <paramref name="document"/> belongs to.</summary>
    internal IReadOnlyList<XamlCleanupDictionary> ApplicationDictionaries(XamlCleanupDocument document) => ApplicationsFor(document).Applications;

    /// <summary>
    /// Every dictionary a StaticResource at <paramref name="element"/> can search: those of its ancestors in the file, the application's,
    /// and all they merge, without regard to order.
    /// </summary>
    internal HashSet<XamlCleanupDictionary> Reachable(XamlCleanupDocument document, Element element)
    {
        var reached = new HashSet<XamlCleanupDictionary>();
        void Add(XamlCleanupDictionary dictionary)
        {
            if (!reached.Add(dictionary)) return;
            if (dictionary.SourceTarget is { } target) Add(target);
            foreach (var merged in dictionary.Merged) Add(merged);
        }
        for (var current = element; current is not null; current = current.Parent)
        {
            if (document.Dictionaries.TryGetValue(current, out var own)) Add(own);
            foreach (var child in current.Children)
                if (IsResourcesProperty(child) && document.Dictionaries.TryGetValue(child, out var local)) Add(local);
        }
        foreach (var application in ApplicationsFor(document).Applications) Add(application);
        return reached;
    }

    /// <summary>
    /// The dictionaries a lookup at <paramref name="element"/> searches before the own entries of <paramref name="destination"/>, in the
    /// order WPF searches them: each enclosing element's resources from the nearest, a dictionary's own entries before its merged ones and
    /// its merged ones from the last, then the applications'. With <paramref name="destination"/> null the search stops at the file's root
    /// element, before the root's resources. Null when the lookup never reaches <paramref name="destination"/>. Every entry is counted,
    /// even one declared after the element, since a DynamicResource there would find it.
    /// </summary>
    internal List<XamlCleanupDictionary>? SearchedBefore(XamlCleanupDocument document, Element element, XamlCleanupDictionary? destination)
    {
        var searched = new List<XamlCleanupDictionary>();
        var visited = new HashSet<XamlCleanupDictionary>();
        bool Reaches(XamlCleanupDictionary dictionary)
        {
            if (!visited.Add(dictionary)) return false;
            if (dictionary == destination) return true;
            if (dictionary.Source is not null) return dictionary.SourceTarget is { } target && Reaches(target);
            if (dictionary.ByKey.Count > 0) searched.Add(dictionary);
            for (int i = dictionary.Merged.Count - 1; i >= 0; i--)
                if (Reaches(dictionary.Merged[i])) return true;
            return false;
        }
        for (var current = element; current is not null; current = current.Parent)
        {
            if (destination is null && current == document.Root) return searched;
            if (document.Dictionaries.TryGetValue(current, out var own) && Reaches(own)) return searched;
            foreach (var child in current.Children)
                if (IsResourcesProperty(child) && document.Dictionaries.TryGetValue(child, out var local) && Reaches(local)) return searched;
        }
        foreach (var application in ApplicationsFor(document).Applications)
        {
            // Each application is a run of its own: what another one holds is never searched before this one's.
            var before = searched.Count;
            var seen = new HashSet<XamlCleanupDictionary>(visited);
            if (Reaches(application)) return searched;
            searched.RemoveRange(before, searched.Count - before);
            visited = seen;
        }
        return null;
    }

    /// <summary>Whether the element is part of a dictionary's entry, such as a brush, rather than markup that uses one.</summary>
    internal static bool InDictionaryEntry(Element element, Func<Element, bool> isValue)
    {
        for (var current = element; current is not null; current = current.Parent)
            if (current.Parent is { } parent && (IsResourcesProperty(parent) || IsDictionaryElement(parent)) && !current.LocalName.Contains('.'))
                return isValue(current);
        return false;
    }

    internal static bool IsResources(Element element) => IsResourcesProperty(element) || IsDictionaryElement(element);
}
