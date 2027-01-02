using WpfStudio.App.ViewModels;
using WpfStudio.Bridge.Xaml;
using WpfStudio.Contracts;
using WpfStudio.Mcp.Tools;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// The bindings that don't work, for extensions.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="views">Knows those of the running application.</param>
/// <param name="ui">The UI thread.</param>
internal sealed class StudioBindingProblems(ShellViewModel shell, IWpfHost views, IUiDispatcher ui) : IBindingProblems
{
    // What the codes of all findings about bindings begin with.
    private const string BindingCode = "XAMLBIND";

    /// <inheritdoc/>
    public async Task<IReadOnlyList<BindingProblem>> FindAsync(CancellationToken cancellationToken = default)
    {
        var known = await ui.ReadAsync(() => OfCode().Concat(OfDesigner()).ToList(), cancellationToken);

        return [.. known, .. await OfRunningAppAsync(cancellationToken)];
    }

    private IEnumerable<BindingProblem> OfCode() => shell.Diagnostics
        .Where(diagnostic => diagnostic.Id.StartsWith(BindingCode, StringComparison.OrdinalIgnoreCase))
        .Select(diagnostic => new BindingProblem(
            BindingProblemOrigin.Code,
            diagnostic.Message,
            diagnostic.Path is { } path ? new ElementSource(path, diagnostic.Line, diagnostic.Column) : null));

    private IEnumerable<BindingProblem> OfDesigner() => shell.Designer.Diagnostics
        .Where(diagnostic => diagnostic.BindingId is not null)
        .Select(diagnostic => new BindingProblem(
            BindingProblemOrigin.Designer,
            diagnostic.Message,
            shell.Designer.SourcePath is { } path && diagnostic.Line is { } line ? new ElementSource(path, line, diagnostic.Column ?? 1) : null)
        {
            Property = diagnostic.Property ?? ""
        });

    private async Task<IEnumerable<BindingProblem>> OfRunningAppAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var live = await views.GetLiveBindingsAsync(refresh: false, cancellationToken);

            return (live?.Issues ?? []).Select(issue => new BindingProblem(BindingProblemOrigin.RunningApp, issue.Explanation, Source: null)
            {
                Element = issue.Element,
                Property = issue.TargetProperty,
                BindingPath = issue.Path ?? ""
            });
        }
        catch (InvalidOperationException)
        {
            // The application can't answer now. What the code and the designer say still counts.
            return [];
        }
    }
}
