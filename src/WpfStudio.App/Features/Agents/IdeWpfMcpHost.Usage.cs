using System.IO;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Showcase;
using WpfStudio.Contracts;
using WpfStudio.Core.IO;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.Usage;
using WpfStudio.Mcp.Tools;
using WpfStudio.Runtime.Design;

namespace WpfStudio.App.Features.Agents;

/// <summary>
/// Usage videos and sample data for an agent. They have a preview process apart from the renders: a render replaces the
/// view a process shows, which would end the recording of it. Videos are made one after another.
/// </summary>
public sealed partial class IdeWpfMcpHost
{
    /// <summary>Device pixels per unit in the picture of the page, as in the showcase window.</summary>
    private const double PictureScale = 2;
    private readonly AgentPreview _usage = new(perf);
    private readonly SemaphoreSlim _oneUsage = new(1, 1);

    private IShowcaseHost Showcases => studio.AttachedShell as IShowcaseHost ?? throw new InvalidOperationException("WpfStudio is still starting. Try again in a moment.");

    private sealed record UsageSubject(string Name, string? Control, string? Markup, UsageFiles Files, UsageScript? Script, IReadOnlyList<string> Controls, string Root, double? Width, double? Height, PreparedView View);

    public async Task<UsageView> DescribeAsync(UsageCall call, CancellationToken cancellationToken)
    {
        var subject = await SubjectAsync(call, 1, cancellationToken).ConfigureAwait(false);
        await _oneUsage.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var preview = _usage.Take();
            try
            {
                var snapshot = await DrawAsync(preview, subject.View, cancellationToken).ConfigureAwait(false);
                var description = snapshot.Success ? await preview.DescribeDemoAsync(new(snapshot.Version), cancellationToken).ConfigureAwait(false) : new(snapshot.Version, false);
                string[] voices = await Task.Run(() => narrator.Voices.Select(voice => voice.Name).ToArray(), cancellationToken).ConfigureAwait(false);
                return new(snapshot, description, subject.Name, subject.Control, subject.Markup, subject.Controls, voices, subject.Script, subject.Files);
            }
            finally { _usage.Release(preview); }
        }
        finally { _oneUsage.Release(); }
    }

    public async Task<UsageMade> MakeAsync(UsageCall call, UsageEdit edit, IProgress<PreviewDemoStatus>? progress, CancellationToken cancellationToken)
    {
        var subject = await SubjectAsync(call, PictureScale, cancellationToken).ConfigureAwait(false);
        var script = edit.ApplyTo(subject.Script, UsageDraft.Title(subject.Name), Path.GetRelativePath(subject.Root, call.Path).Replace('\\', '/'), subject.Markup, subject.Width, subject.Height, subject.Control);
        await _oneUsage.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var preview = _usage.Take();
            try
            {
                var snapshot = await DrawAsync(preview, subject.View, cancellationToken).ConfigureAwait(false);
                if (!snapshot.Success)
                    throw new InvalidOperationException($"{subject.Name} could not be drawn, so there is no video: {snapshot.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == "Error")?.Message ?? snapshot.Status}");
                UsageVideo video;
                try { video = await UsageVideoMaker.PublishAsync(preview, snapshot, script, subject.Files, narrator, progress, cancellationToken).ConfigureAwait(false); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or TimeoutException) { throw new InvalidOperationException("The video could not be made: " + exception.Message, exception); }
                messenger.Send(new UsagePublishedMessage(this, subject.Files.Directory, subject.Name));
                return new(subject.Files, script, video.Seconds, video.Results, video.VoiceProblem, await SheetAsync(video, cancellationToken).ConfigureAwait(false));
            }
            finally { _usage.Release(preview); }
        }
        finally { _oneUsage.Release(); }
    }

    private static async Task<byte[]?> SheetAsync(UsageVideo video, CancellationToken cancellationToken)
    {
        var stills = new List<byte[]>();
        foreach (var result in video.Results.Take(UsageSheet.MaximumPictures))
            if (result.StillPath is { } still) stills.Add(await SharedFile.ReadAllBytesAsync(still, cancellationToken).ConfigureAwait(false));
        return await Task.Run(() => UsageSheet.Make(stills), cancellationToken).ConfigureAwait(false);
    }

    private async Task<UsageSubject> SubjectAsync(UsageCall call, double scale, CancellationToken cancellationToken)
    {
        IReadOnlyList<ShowcaseSubject> controls = [];
        string root = "", project = "";
        await dispatcher.InvokeAsync(() =>
        {
            controls = Showcases.ShowcaseControls(call.Path);
            root = Showcases.DocumentationRoot(call.Path);
            project = Showcases.ProjectDirectory(call.Path);
        }, cancellationToken).ConfigureAwait(false);
        string[] names = [.. controls.Select(control => control.ControlType!)];
        var chosen = call.Control is not { } wanted ? null
            : controls.FirstOrDefault(control => control.ControlType == wanted) ?? controls.FirstOrDefault(control => control.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"The project has no control named '{wanted}'. " + (names.Length == 0 ? "It declares none, or WpfStudio is still reading it." : $"Its controls are: {string.Join(", ", names)}."));
        if (chosen is null && call.Markup is not null) throw new InvalidOperationException("Markup is how a control is written, so it needs the control's name as well.");

        string name = chosen?.Name ?? Path.GetFileNameWithoutExtension(call.Path);
        var files = await UsageFiles.FindAsync(root, UsageOwner.Of(root, name, call.Path, chosen?.ControlType, project), cancellationToken).ConfigureAwait(false);
        UsageScript? script;
        try { script = await UsageScript.LoadAsync(files.Script, cancellationToken).ConfigureAwait(false); }
        catch (InvalidDataException exception) { throw new InvalidOperationException(exception.Message + " Correct or delete it: " + files.Script, exception); }
        string? markup = chosen is null ? null : call.Markup ?? script?.Sample ?? chosen.Sample;
        var size = chosen is null ? ShowcaseViewModel.ViewSize : ShowcaseViewModel.ControlSize;
        bool chosenSize = call.Width is not null || call.Height is not null;
        double? width = chosenSize ? call.Width ?? size.Width : script?.Width, height = chosenSize ? call.Height ?? size.Height : script?.Height;
        var view = await PrepareAsync(new(call.Path, width ?? size.Width, height ?? size.Height, chosen is null && width is null, null, XamlPreviewMode.Source, call.Sample), cancellationToken).ConfigureAwait(false);
        var request = view.Request with { Variant = new(Scale: scale) };
        if (chosen is not null)
            request = request with { Path = Path.Combine(request.ProjectDirectory ?? "", chosen.Name + ".sample.xaml"), Text = UsageMarkup.Page(markup!, chosen.Namespace), ViewTypeName = null };
        return new(name, chosen?.ControlType, markup, files, script, names, root, width, height, view with { Request = request });
    }

    public async Task<UsageSampleValues> SampleValuesAsync(string path, IReadOnlyList<PreviewSampleValue>? values, CancellationToken cancellationToken)
    {
        var call = new WpfRenderCall(path, ShowcaseViewModel.ViewSize.Width, ShowcaseViewModel.ViewSize.Height, true, null, XamlPreviewMode.Source);
        var view = await PrepareAsync(call, cancellationToken).ConfigureAwait(false);
        string directory = view.Request.ProjectDirectory ?? throw new InvalidOperationException("The view belongs to no folder that could keep its values.");
        if (values is not null)
        {
            try { await PreviewSampleCatalog.SaveAsync(directory, values, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                throw new InvalidOperationException($"{PreviewSampleCatalog.FileName} could not be written: {exception.Message}", exception);
            }
            view = await PrepareAsync(call, cancellationToken).ConfigureAwait(false);
        }
        var catalog = await PreviewSampleCatalog.LoadAsync(directory, cancellationToken).ConfigureAwait(false);
        var preview = _renders.Take();
        try
        {
            var snapshot = await DrawAsync(preview, view, cancellationToken).ConfigureAwait(false);
            if (!snapshot.Success) throw new InvalidOperationException("The view could not be drawn, so its data is not known. xaml_preview_render says why.");
            PreviewSampleMember[] members = [.. (snapshot.DesignData ?? []).SelectMany(data => data.Members ?? []).DistinctBy(member => member.Key)];
            string? warning = catalog.Warning ?? (view.Source.Project is null ? "WpfStudio has not read this file into a project yet, so the types it binds to are not known. A new file is read within moments; otherwise add it to its project." : null);
            return new(catalog.Path!, members, warning);
        }
        finally { _renders.Release(preview); }
    }
}
