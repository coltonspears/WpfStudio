namespace WpfStudio.Core.Wpf.XamlToolbox;

/// <summary>
/// Learns what bindings at the caret can name by asking XAML binding completion, which already knows the DataContext type
/// (from <c>d:DataContext</c>, <c>DataContext</c> and item templates): a probe element is put at the caret in a copy of the
/// text, and completion is asked for inside its <c>{Binding }</c>. Nothing is written to the document.
/// </summary>
public static class XamlToolboxBindingProbe
{
    private const string Marker = "{Binding ";

    /// <summary>A copy of <paramref name="document"/> with a binding at <paramref name="caret"/>, and where to ask for its members.</summary>
    public static (string Text, int Position) Members(string document, int caret) =>
        Probe(document, caret, "<TextBlock Text=\"{Binding }\" />");

    /// <summary>The same for one item of <paramref name="collection"/>: a DataGrid column bound inside a DataGrid over it.</summary>
    public static (string Text, int Position) ItemMembers(string document, int caret, string collection) =>
        Probe(document, caret, $"<DataGrid ItemsSource=\"{{Binding {collection}}}\"><DataGrid.Columns><DataGridTextColumn Binding=\"{{Binding }}\" /></DataGrid.Columns></DataGrid>");

    private static (string Text, int Position) Probe(string document, int caret, string probe)
    {
        caret = Math.Clamp(caret, 0, document.Length);
        return (document.Insert(caret, probe), caret + probe.LastIndexOf(Marker, StringComparison.Ordinal) + Marker.Length);
    }

    /// <summary>
    /// The members out of completion entries whose description reads "Type Owner.Name", as binding completion writes them.
    /// Entries that do not read so are left out.
    /// </summary>
    public static IReadOnlyList<XamlToolboxMember> Parse(IEnumerable<(string Name, string? Description)> entries)
    {
        var members = new List<XamlToolboxMember>();
        foreach (var (name, description) in entries)
        {
            if (description is null || !description.EndsWith("." + name, StringComparison.Ordinal)) continue;
            var space = description.LastIndexOf(' ');
            if (space <= 0) continue;
            members.Add(new(name, description[..space].Trim()));
        }
        return members;
    }
}
