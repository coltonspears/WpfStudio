using System.IO;
using System.Xml;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.App.Features.TemplateCopy;
using WpfStudio.Contracts;
using WpfStudio.Core.Text;
using WpfStudio.Core.Xaml.TemplateCopy;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// "Edit a copy of the template/style": the overlay asks for the theme, key and destination, WPF's own theme dictionary
/// supplies the XAML on a thread of its own, and the change review applies the resource and the element's new reference as
/// one change. Only WPF's own controls: the IDE never loads the user's assemblies into its own process.
/// </summary>
public sealed partial class ShellViewModel
{
    private const string TemplateCopyStale = "The XAML document changed. Put the caret on the control and try again.";
    /// <summary>At most this many project files are read to list the dictionaries a copy can go to.</summary>
    private const int TemplateCopyFileLimit = 200;
    private TemplateCopyViewModel? _templateCopy;

    /// <summary>The overlay for the copy's choices.</summary>
    public TemplateCopyViewModel TemplateCopy => _templateCopy ??= new(SubmitTemplateCopyAsync);

    [RelayCommand]
    private Task EditTemplateCopyAsync() => GuardAsync(() => OpenTemplateCopyAsync(ActiveDocument, TemplateCopyKind.Template));

    [RelayCommand]
    private Task EditStyleCopyAsync() => GuardAsync(() => OpenTemplateCopyAsync(ActiveDocument, TemplateCopyKind.Style));

    /// <summary>Opens the overlay for the control whose start tag holds <paramref name="offset"/> (the caret when null), or says on the status bar why not.</summary>
    internal async Task OpenTemplateCopyAsync(EditorViewModel? editor, TemplateCopyKind kind, int? offset = null)
    {
        if (editor is not { IsXaml: true })
        {
            Status = "Open a XAML file and put the caret on a control, such as <Button>.";
            return;
        }
        if (editor.IsReadOnly)
        {
            Status = "This file is read-only, so a copy cannot be added to it.";
            return;
        }
        var state = editor.State;
        var source = new TemplateCopyDocument(state.Path, state.Content, state.Version);
        int at = Math.Clamp(offset ?? state.CaretOffset, 0, source.Text.Length);
        var element = await Task.Run(() => TemplateCopyTarget.Find(source.Text, at), _lifetime.Token);
        if (element is null)
        {
            Status = "Put the caret on a control's start tag, such as <Button>, and try again. The file must be well-formed XAML.";
            return;
        }
        if (TemplateCopyExtractor.ControlType(element) is not { } type)
        {
            Status = TemplateCopyExtractor.WhyNot(element);
            return;
        }
        var destinations = await TemplateCopyDestinationsAsync(editor, source, element);
        if (!TemplateCopySourceCurrent(editor, source))
        {
            Status = TemplateCopyStale;
            return;
        }
        TemplateCopy.Open(editor, source, element, type, kind, destinations);
    }

    /// <summary>The overlay's Apply: a failure goes back to the overlay, which stays open to change the choice.</summary>
    private async Task<string?> SubmitTemplateCopyAsync(TemplateCopyViewModel form)
    {
        if (form is not { Editor: { } editor, Source: { } source, Element: { } element, ControlType: { } type, Destination: { } destination }) return null;
        if (!TemplateCopySourceCurrent(editor, source))
        {
            form.Close();
            Status = TemplateCopyStale;
            return null;
        }
        // Every choice is taken now, together: the read below takes a moment, and the plan must use the choices it was asked with.
        var (theme, kind, title) = (form.Theme, form.Kind, form.Title);
        string? key = form.UsesImplicit ? null : form.Key.Trim();
        TemplateCopyExtraction extraction;
        try
        {
            extraction = await TemplateCopyExtractor.ExtractAsync(type, theme, kind, _lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            form.Close();
            return null;
        }
        if (extraction.Error is { } error || extraction.Xaml is not { } xaml) return extraction.Error ?? "The copy came back empty.";
        var plan = await Task.Run(() => TemplateCopyPlanner.Plan(new(source, element.Start, kind, element.LocalName, xaml, key, destination.Kind, destination.File)), _lifetime.Token);
        if (plan.Error is { } planError) return planError;
        if (!TemplateCopySourceCurrent(editor, source))
        {
            form.Close();
            Status = TemplateCopyStale;
            return null;
        }
        form.Close();
        // The review reuses the XAML refactorings' path: it checks the snapshot again, opens the dictionary it changes, and goes to the copy.
        var request = new XamlRefactoringRequest(new XamlCompletionRequest(source.Path, source.Text, element.Start, source.Version));
        await GuardAsync(() => ReviewXamlRefactoringAsync(editor, request, title, new XamlRefactoringResult(new WorkspaceEditResult(plan.Edits, plan.Notes), null, plan.Open)));
        return null;
    }

    private bool TemplateCopySourceCurrent(EditorViewModel editor, TemplateCopyDocument source)
    {
        var state = editor.State;
        return !_disposed && Documents.Contains(editor) && _store.Find(state.Path) == state && !editor.IsReadOnly
            && state.Version == source.Version && state.Content == source.Text;
    }

    /// <summary>
    /// The element, this file, App.xaml and the project's other resource dictionaries, each with the keys it holds. Files that are
    /// open are read from their buffers; the others from disk, off the UI thread.
    /// </summary>
    private async Task<IReadOnlyList<TemplateCopyDestination>> TemplateCopyDestinationsAsync(EditorViewModel editor, TemplateCopyDocument source, TemplateCopyElement element)
    {
        var destinations = new List<TemplateCopyDestination>();
        if (!element.IsRoot)
            destinations.Add(new(TemplateCopyDestinationKind.Element, $"This element (<{element.QualifiedName}>)", TemplateCopyPlanner.Keys(source.Text, element.Start, TemplateCopyDestinationKind.Element)));
        destinations.Add(new(TemplateCopyDestinationKind.Root, $"This file ({Path.GetFileName(source.Path)})", TemplateCopyPlanner.Keys(source.Text, 0, TemplateCopyDestinationKind.Root)));

        var project = editor.XamlProject ?? Projects.FirstOrDefault(candidate => candidate.Files.Any(file => SamePath(file.Path, source.Path)));
        if (project is null) return destinations;
        var files = project.Files.Where(file => !file.IsGenerated && Path.GetExtension(file.Path).Equals(".xaml", StringComparison.OrdinalIgnoreCase) && !SamePath(file.Path, source.Path))
            .OrderBy(file => file.Kind == "ApplicationDefinition" ? 0 : 1).Take(TemplateCopyFileLimit).ToArray();
        // Buffers are read here, on the UI thread; the rest of the files on a worker.
        var open = files.Select(file => _store.Find(file.Path)).OfType<Core.Documents.DocumentState>()
            .ToDictionary(document => document.Path, document => new TemplateCopyDocument(document.Path, document.Content, document.Version), StringComparer.OrdinalIgnoreCase);
        var read = await Task.Run(() => files.Select(file => (File: file, Document: open.GetValueOrDefault(Path.GetFullPath(file.Path)) ?? ReadTemplateCopyFile(file.Path)))
            .Where(entry => entry.Document is not null).ToArray(), _lifetime.Token);
        var application = read.FirstOrDefault(entry => entry.File.Kind == "ApplicationDefinition" && RootName(entry.Document!.Text) == "Application");
        if (application.Document is { } app)
            destinations.Add(new(TemplateCopyDestinationKind.File, $"Application ({Path.GetFileName(app.Path)})", TemplateCopyPlanner.Keys(app.Text, 0, TemplateCopyDestinationKind.File), app));
        string folder = Path.GetDirectoryName(project.ProjectPath) ?? "";
        foreach (var (_, dictionary) in read.Where(entry => RootName(entry.Document!.Text) == "ResourceDictionary").OrderBy(entry => entry.File.Path, StringComparer.OrdinalIgnoreCase))
        {
            string label = Path.GetRelativePath(folder, dictionary!.Path).Replace('\\', '/');
            string? warning = TemplateCopyPlanner.IsMerged(dictionary.Path, [application.Document?.Text ?? "", source.Text]) ? null
                : $"{Path.GetFileName(dictionary.Path)} is not merged into App.xaml or this file. Merge it, or the StaticResource to the copy is not found when the view loads.";
            destinations.Add(new(TemplateCopyDestinationKind.File, label, TemplateCopyPlanner.Keys(dictionary.Text, 0, TemplateCopyDestinationKind.File), dictionary, warning));
        }
        return destinations;

        static bool SamePath(string left, string right) => Path.GetFullPath(left).Equals(Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A closed file's text as the editor would open it, or null when it cannot be read.</summary>
    private static TemplateCopyDocument? ReadTemplateCopyFile(string path)
    {
        try
        {
            return new(Path.GetFullPath(path), TextEncoding.Decode(File.ReadAllBytes(path)).Text, 0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The local name of a XAML file's root element, or null when it does not read as XML.</summary>
    private static string? RootName(string text)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return reader.MoveToContent() == XmlNodeType.Element ? reader.LocalName : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }
}
