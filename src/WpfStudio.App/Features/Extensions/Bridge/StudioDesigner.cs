using System.ComponentModel;
using WpfStudio.App.Features.Designer;
using WpfStudio.App.ViewModels;
using WpfStudio.Bridge.Xaml;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.App.Features.Extensions.Bridge;

/// <summary>
/// The XAML designer, for extensions.
/// </summary>
/// <param name="shell">The window.</param>
/// <param name="documents">Opens files.</param>
/// <param name="ui">The UI thread.</param>
internal sealed class StudioDesigner(ShellViewModel shell, IIdeDocuments documents, IUiDispatcher ui) : IXamlDesigner
{
    private static readonly string[] s_followed = [nameof(DesignerViewModel.Image), nameof(DesignerViewModel.IsCurrent), nameof(DesignerViewModel.SelectedNode)];

    private DesignerViewModel Designer => shell.Designer;

    /// <inheritdoc/>
    public Task<bool> OpenAsync(string path, CancellationToken cancellationToken = default) => ui.RunAsync(
        async () =>
        {
            if (await documents.OpenAsync(path) is null || shell.Documents.FirstOrDefault(open => IsSame(open.State.Path, path)) is not { } editor)
            {
                return false;
            }

            await ((ISplitDesignerShell)shell).OpenDesignerAsync(editor);

            return IsSame(Designer.SourcePath, path);
        },
        cancellationToken);

    /// <inheritdoc/>
    public Task<DesignerState?> ReadAsync(CancellationToken cancellationToken = default) => ui.ReadAsync(
        () => Designer.SourcePath is { } path
            ? new DesignerState(
                path,
                Designer.IsCurrent,
                Designer.Status,
                Designer.Image ?? [],
                [.. Flatten(Designer.Tree).Select(node => node.Node.ToElement())],
                Designer.SelectedNode?.Node.Id,
                [.. Designer.Diagnostics.Select(diagnostic => diagnostic.Message)])
            : null,
        cancellationToken);

    /// <inheritdoc/>
    public Task<bool> SelectAsync(string elementId, CancellationToken cancellationToken = default) => ui.ReadAsync(
        () =>
        {
            if (Flatten(Designer.Tree).FirstOrDefault(node => node.Node.Id == elementId) is not { } found)
            {
                return false;
            }

            Designer.SelectedNode = found;

            return true;
        },
        cancellationToken);

    /// <inheritdoc/>
    public Task<IReadOnlyList<ElementProperty>> ReadPropertiesAsync(CancellationToken cancellationToken = default) => ui.RunAsync<IReadOnlyList<ElementProperty>>(
        async () =>
        {
            // The properties of an element come from the process that draws, a moment after it was selected.
            await Designer.WaitUntilAsync(() => Designer.IsSelectionRead || !Designer.IsCurrent, cancellationToken);

            return [.. Designer.Properties.Select(property => property.ToProperty())];
        },
        cancellationToken);

    /// <inheritdoc/>
    public IDisposable Follow(Action changed)
    {
        Designer.PropertyChanged += OnChanged;

        return new OnDispose(() => Designer.PropertyChanged -= OnChanged);

        void OnChanged(object? sender, PropertyChangedEventArgs args)
        {
            if (s_followed.Contains(args.PropertyName))
            {
                ui.Post(changed);
            }
        }
    }

    private static bool IsSame(string? first, string second) => second.Equals(first, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<DesignerNode> Flatten(IEnumerable<DesignerNode> nodes) => nodes.SelectMany(node => Flatten(node.Children).Prepend(node));
}
