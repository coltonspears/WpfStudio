namespace WpfStudio.Core.Projects.Dependencies;

/// <summary>
/// The assemblies a project's XAML can reach, which the compiler does not see: those named in <c>clr-namespace:…;assembly=Name</c>,
/// those whose resources a pack URI (<c>/Name;component/…</c>) loads, and the XAML namespace URIs declared with <c>xmlns</c>, which
/// an assembly maps to its types with XmlnsDefinition. Read once per project; each reference is then a lookup. Names are compared
/// without case, which can only make more assemblies count as used.
/// </summary>
public sealed class DependencyXamlScan
{
    private readonly HashSet<string> _assemblies = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _namespaces = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> Assemblies => _assemblies;
    public IReadOnlyCollection<string> Namespaces => _namespaces;

    /// <summary>Adds what one XAML file names.</summary>
    public void Add(string xaml)
    {
        AddAssemblyNames(xaml);
        AddComponentNames(xaml);
        AddNamespaces(xaml);
    }

    /// <summary>Whether the XAML names the assembly, or declares one of the XAML namespaces it defines.</summary>
    public bool Mentions(string assemblyName, IEnumerable<string> xmlnsDefinitions) =>
        _assemblies.Contains(assemblyName) || xmlnsDefinitions.Any(_namespaces.Contains);

    private void AddAssemblyNames(string xaml)
    {
        const string Marker = "assembly=";
        for (int at = xaml.IndexOf(Marker, StringComparison.OrdinalIgnoreCase); at >= 0; at = xaml.IndexOf(Marker, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            int start = at + Marker.Length;
            while (start < xaml.Length && char.IsWhiteSpace(xaml[start])) start++;
            int end = start;
            while (end < xaml.Length && xaml[end] is not ('"' or '\'' or ';' or '<' or '>') && !char.IsWhiteSpace(xaml[end])) end++;
            if (end > start) _assemblies.Add(xaml[start..end]);
        }
    }

    // "/Name;component/Themes/Generic.xaml", "pack://application:,,,/Name;v1.0.0.0;component/…" and "Name;component/…" all load Name's resources.
    private void AddComponentNames(string xaml)
    {
        const string Marker = ";component";
        for (int at = xaml.IndexOf(Marker, StringComparison.OrdinalIgnoreCase); at >= 0; at = xaml.IndexOf(Marker, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            int start = at;
            while (start > 0 && xaml[start - 1] is not ('/' or '"' or '\'' or ',' or '=' or '>' or '{') && !char.IsWhiteSpace(xaml[start - 1])) start--;
            var name = xaml[start..at].Split(';')[0].Trim();
            if (name.Length > 0) _assemblies.Add(name);
        }
    }

    private void AddNamespaces(string xaml)
    {
        for (int at = xaml.IndexOf("xmlns", StringComparison.Ordinal); at >= 0; at = xaml.IndexOf("xmlns", at + 5, StringComparison.Ordinal))
        {
            int index = at + 5;
            if (index < xaml.Length && xaml[index] == ':') while (index < xaml.Length && xaml[index] != '=' && !char.IsWhiteSpace(xaml[index]) && xaml[index] != '>') index++;
            while (index < xaml.Length && char.IsWhiteSpace(xaml[index])) index++;
            if (index >= xaml.Length || xaml[index] != '=') continue;
            index++;
            while (index < xaml.Length && char.IsWhiteSpace(xaml[index])) index++;
            if (index >= xaml.Length || xaml[index] is not ('"' or '\'')) continue;
            var quote = xaml[index];
            int close = xaml.IndexOf(quote, index + 1);
            if (close < 0) break;
            _namespaces.Add(xaml[(index + 1)..close].Trim());
        }
    }
}
