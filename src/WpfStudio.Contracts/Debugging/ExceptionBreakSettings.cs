using System.Text.Json.Serialization;

namespace WpfStudio.Contracts.Debugging;

/// <summary>Which thrown exceptions stop the program, when stopping on thrown exceptions is on.</summary>
public enum ThrownExceptionScope
{
    /// <summary>Every exception type.</summary>
    Every,
    /// <summary>Only the listed types.</summary>
    OnlyListed,
    /// <summary>Every type except the listed ones.</summary>
    AllButListed
}

/// <summary>One entry of <c>filterOptions</c>. netcoredbg reads the condition as exception type names separated by spaces, and a leading <c>!</c> as "all but these".</summary>
public sealed record ExceptionFilterOption(string FilterId, string Condition);

/// <summary>The arguments of one <c>setExceptionBreakpoints</c> request, and what the adapter could not be asked for.</summary>
/// <param name="Note">Why the request asks for less or more than the settings say; empty when it asks for exactly that.</param>
public sealed record ExceptionBreakRequest(IReadOnlyList<string> Filters, IReadOnlyList<ExceptionFilterOption> FilterOptions, string Note);

/// <summary>
/// Which exceptions stop the debugged program. Kept per workspace beside the breakpoints. The defaults are what the
/// debugger did before these settings existed: stop where an exception leaves the solution's own code unhandled, not where it is thrown.
/// </summary>
public sealed record ExceptionBreakSettings
{
    public static ExceptionBreakSettings Default { get; } = new();

    /// <summary>Stop where an exception is thrown, before any handler runs.</summary>
    public bool BreakWhenThrown { get; init; }

    [JsonConverter(typeof(JsonStringEnumConverter<ThrownExceptionScope>))]
    public ThrownExceptionScope ThrownScope { get; init; }

    /// <summary>Full type names, such as <c>System.InvalidOperationException</c>. The adapter compares them exactly: a derived type is another type.</summary>
    public IReadOnlyList<string> Types { get; init; } = [];
    /// <summary>Stop where an exception leaves the solution's own code without being handled there.</summary>
    public bool BreakWhenUserUnhandled { get; init; } = true;

    /// <summary>The types a debugging session of a WPF application most often wants to hear about, offered when adding one.</summary>
    public static IReadOnlyList<string> CommonTypes { get; } =
    [
        "System.NullReferenceException",
        "System.InvalidOperationException",
        "System.ArgumentException",
        "System.ArgumentNullException",
        "System.ArgumentOutOfRangeException",
        "System.InvalidCastException",
        "System.FormatException",
        "System.NotSupportedException",
        "System.NotImplementedException",
        "System.ObjectDisposedException",
        "System.IndexOutOfRangeException",
        "System.Collections.Generic.KeyNotFoundException",
        "System.OperationCanceledException",
        "System.Threading.Tasks.TaskCanceledException",
        "System.TimeoutException",
        "System.UnauthorizedAccessException",
        "System.IO.IOException",
        "System.IO.FileNotFoundException",
        "System.IO.DirectoryNotFoundException",
        "System.Net.Http.HttpRequestException",
        "System.Text.Json.JsonException",
        "System.Xml.XmlException",
        "System.Xaml.XamlObjectWriterException",
        "System.Windows.Markup.XamlParseException",
        "System.Windows.ResourceReferenceKeyNotFoundException",
        "System.Windows.Data.ValueUnavailableException",
        "System.Reflection.TargetInvocationException",
        "System.TypeInitializationException",
        "System.MissingMethodException",
        "System.StackOverflowException",
        "System.OutOfMemoryException"
    ];

    /// <summary>
    /// A type name as the adapter compares it: trimmed, without <c>global::</c>. Null when the text cannot be a type name,
    /// because a name with a space or comma in it would be read as two names, and a leading <c>!</c> as "all but".
    /// </summary>
    public static string? NormalizeType(string? text)
    {
        var name = (text ?? "").Trim();
        if (name.StartsWith("global::", StringComparison.Ordinal)) name = name[8..];
        if (name.Length == 0 || name.Length > 512 || name[0] == '.' || name[^1] == '.' || name.Contains("..", StringComparison.Ordinal)) return null;
        foreach (var c in name)
            if (!(char.IsLetterOrDigit(c) || c is '.' or '_' or '+' or '`')) return null;
        return char.IsDigit(name[0]) ? null : name;
    }

    /// <summary>The same settings with every type name normalized, and names that cannot be type names or repeat an earlier one left out.</summary>
    public ExceptionBreakSettings Normalized() => this with { Types = [.. Types.Select(NormalizeType).OfType<string>().Distinct(StringComparer.Ordinal)] };

    /// <summary>
    /// What to ask an adapter for. One that named no exception filters gets the two filters the debugger has always sent, so
    /// it behaves as it did. One that named its filters is asked only for those, and for type conditions only when it takes them.
    /// </summary>
    public ExceptionBreakRequest ToRequest(DebugCapabilities capabilities)
    {
        var settings = Normalized();
        var listed = settings.ThrownScope != ThrownExceptionScope.Every;
        // "Only the listed types" with nothing listed stops on no thrown exception; "all but" nothing is every type.
        var thrown = settings.BreakWhenThrown && !(settings.ThrownScope == ThrownExceptionScope.OnlyListed && settings.Types.Count == 0);
        var byType = thrown && listed && settings.Types.Count > 0;
        var filters = new List<string>();
        if (capabilities.ExceptionFilters.Count == 0)
        {
            if (thrown) filters.Add(DebugCapabilities.ThrownFilter);
            if (settings.BreakWhenUserUnhandled) filters.Add(DebugCapabilities.UserUnhandledFilter);
            return new(filters, [], byType ? "This debugger did not say it can tell exception types apart, so it stops on every thrown exception." : "");
        }
        var options = new List<ExceptionFilterOption>();
        var notes = new List<string>();
        if (thrown && !capabilities.HasExceptionFilter(DebugCapabilities.ThrownFilter)) notes.Add("This debugger cannot stop where an exception is thrown.");
        else if (byType && capabilities.ExceptionFilterOptions)
            options.Add(new(DebugCapabilities.ThrownFilter, (settings.ThrownScope == ThrownExceptionScope.AllButListed ? "!" : "") + string.Join(' ', settings.Types)));
        else if (thrown)
        {
            filters.Add(DebugCapabilities.ThrownFilter);
            if (byType) notes.Add("This debugger cannot tell exception types apart, so it stops on every thrown exception.");
        }
        if (settings.BreakWhenUserUnhandled)
        {
            if (capabilities.HasExceptionFilter(DebugCapabilities.UserUnhandledFilter)) filters.Add(DebugCapabilities.UserUnhandledFilter);
            else notes.Add("This debugger cannot stop where an exception leaves your code unhandled.");
        }
        return new(filters, options, string.Join(' ', notes));
    }
}
