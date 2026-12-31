using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WpfStudio.App.Tests.BindingTrace;

/// <summary>
/// Collects the binding errors that WPF reports, from <see cref="Start"/> until it is disposed. A name in a binding that no longer fits
/// is neither a build error nor an exception, only such a report.
/// </summary>
internal sealed partial class BindingErrorListener : TraceListener
{
    /// <summary>
    /// Two bindings of WPF's own row template, whose header and details parts look for the grid around them. A grid can throw a row
    /// away before WPF gets to attach its bindings, as when its items are replaced twice in a row, and by then there is no grid to find.
    /// Every such report in the window test came from a row like that: no parent, no owner and WPF's {DisconnectedItem} for an item.
    /// Nothing in this repository writes these two bindings, so nothing here can break or mend them.
    /// </summary>
    private static readonly string[] _reportsOfDiscardedGridRows =
    [
        "Cannot find source for binding with reference 'RelativeSource FindAncestor, AncestorType='System.Windows.Controls.DataGrid', AncestorLevel='1''. "
            + "BindingExpression:Path=AreRowDetailsFrozen; DataItem=null; target element is 'DataGridDetailsPresenter' ",
        "Cannot find source for binding with reference 'RelativeSource FindAncestor, AncestorType='System.Windows.Controls.DataGrid', AncestorLevel='1''. "
            + "BindingExpression:Path=HeadersVisibility; DataItem=null; target element is 'DataGridRowHeader' "
    ];

    private readonly TraceSource _source = PresentationTraceSources.DataBindingSource;
    private readonly SourceLevels _level;

    private BindingErrorListener(SourceLevels level)
    {
        _level = level;
        _source.Switch.Level = SourceLevels.Error;
        _source.Listeners.Add(this);
    }

    /// <summary>
    /// What was reported, each kind of error once however many elements it came from.
    /// </summary>
    public List<string> Messages { get; } = [];

    public static BindingErrorListener Start()
    {
        // Read before the refresh, which turns the level off: a listener that started earlier is to go on hearing once this one ends.
        var level = PresentationTraceSources.DataBindingSource.Switch.Level;
        // Without this, WPF reports to a listener only while a debugger is attached.
        PresentationTraceSources.Refresh();
        return new BindingErrorListener(level);
    }

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? message) => Add(message);

    public override void TraceEvent(TraceEventCache? eventCache, string source, TraceEventType eventType, int id, string? format, params object?[]? args) =>
        Add(format is null || args is null ? format : string.Format(CultureInfo.InvariantCulture, format, args));

    // TraceListener asks for these two. WPF reports through TraceEvent only.
    public override void Write(string? message) => Add(message);

    public override void WriteLine(string? message) => Add(message);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _source.Listeners.Remove(this);
            _source.Switch.Level = _level;
        }
        base.Dispose(disposing);
    }

    private void Add(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }
        if (_reportsOfDiscardedGridRows.Any(known => message.StartsWith(known, StringComparison.Ordinal)))
        {
            return;
        }
        string kind = HashCodes().Replace(message, "");
        if (!Messages.Contains(kind))
        {
            Messages.Add(kind);
        }
    }

    /// <summary>
    /// What tells two elements of the same kind apart in a report.
    /// </summary>
    [GeneratedRegex(@" \(HashCode=-?\d+\)")]
    private static partial Regex HashCodes();
}
