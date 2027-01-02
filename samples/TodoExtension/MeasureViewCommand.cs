using WpfStudio.Bridge.Xaml;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;

namespace TodoExtension;

/// <summary>
/// Draws the XAML file in the editor and says how large it is.
/// </summary>
/// <param name="documents">The open files.</param>
/// <param name="previews">Draws XAML files.</param>
/// <param name="status">The status bar.</param>
public sealed class MeasureViewCommand(IIdeDocuments documents, IXamlPreviews previews, IIdeStatus status) : ICommandHandler
{
    private string? Path => documents.Active?.Path is { } path && path.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) ? path : null;

    /// <inheritdoc/>
    public void Refresh(ContributedCommand command) => command.IsEnabled = Path is not null;

    /// <inheritdoc/>
    public async Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default)
    {
        if (Path is not { } path)
        {
            return;
        }

        var preview = await previews.DrawAsync(new XamlPreviewRequest(path), cancellationToken);
        var file = System.IO.Path.GetFileName(path);
        status.Text = preview.Picture.Count == 0
            ? $"{file} could not be drawn. {preview.Problems.FirstOrDefault()}"
            : $"{file} is {preview.Width} × {preview.Height} pixels large.";
    }
}
