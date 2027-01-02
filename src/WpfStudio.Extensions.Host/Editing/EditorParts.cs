using System.ComponentModel.Composition;
using System.ComponentModel.Composition.Hosting;
using System.ComponentModel.Composition.Primitives;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.VisualStudio.Language.Intellisense.AsyncCompletion.Implementation;
using Microsoft.VisualStudio.Language.Intellisense.Implementation;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.BraceCompletion.Implementation;
using Microsoft.VisualStudio.Text.BufferUndoManager.Implementation;
using Microsoft.VisualStudio.Text.Implementation;
using Microsoft.VisualStudio.Text.Operations.Standalone;
using Microsoft.VisualStudio.Text.Outlining;
using Microsoft.VisualStudio.Text.Outlining.Implementation;
using WpfStudio.Extensions.Content;
using WpfStudio.Extensions.Host.Composition;
using WpfStudio.Extensions.Host.Documents;
using WpfStudio.Extensions.Host.Editing.Adapters;
using WpfStudio.Extensions.Host.Editing.Buffers;
using WpfStudio.Extensions.Host.Editing.Defaults;
using WpfStudio.Extensions.Host.Editing.Formats;
using WpfStudio.Extensions.Host.Editing.GuestEditors;
using WpfStudio.Extensions.Host.Editing.Languages;
using WpfStudio.Extensions.Host.Editing.Languages.Braces;
using WpfStudio.Extensions.Host.Editing.Languages.Actions;
using WpfStudio.Extensions.Host.Editing.Languages.Completion;
using WpfStudio.Extensions.Host.Editing.Languages.Hover;
using WpfStudio.Extensions.Host.Editing.Languages.Lists;
using WpfStudio.Extensions.Host.Editing.Languages.Popups;
using WpfStudio.Extensions.Host.Editing.Languages.Regions;
using WpfStudio.Extensions.Host.Editing.Languages.Servers;
using WpfStudio.Extensions.Host.Editing.Languages.Signatures;
using WpfStudio.Extensions.Host.Editing.Languages.Lenses;
using WpfStudio.Extensions.Host.Editing.Parts;
using WpfStudio.Extensions.Host.Editing.ToolTips;
using WpfStudio.Extensions.Host.Editing.Undo;
using WpfStudio.Extensions.Host.Editing.Views;
using WpfStudio.Extensions.Host.Editing.Words;
using WpfStudio.Extensions.Host.Services;
using WpfStudio.Extensions.Host.Solutions;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Ide.Documents;
using WpfStudio.LanguageServers;

namespace WpfStudio.Extensions.Host.Editing;

/// <summary>
/// The parts of the editor that those of extensions import: Microsoft's own as far as they are published, and ours for the rest.
/// </summary>
/// <param name="theme">The colors of the window.</param>
/// <param name="files">The documents of the window.</param>
/// <param name="documents">The same in the form that extensions know.</param>
/// <param name="projects">The projects of the solution.</param>
/// <param name="router">Runs commands.</param>
/// <param name="priority">The extensions that want to see commands first.</param>
/// <param name="servers">Runs language servers.</param>
/// <param name="content">The files that extensions bring.</param>
/// <param name="maker">Makes editors look like those of the window.</param>
/// <param name="troubles">Takes what goes wrong in extensions.</param>
/// <param name="messenger">Takes news.</param>
internal sealed class EditorParts(
    IIdeTheme theme,
    IIdeDocuments files,
    IRunningDocuments documents,
    IOpenProjects projects,
    CommandRouter router,
    PriorityCommands priority,
    ILanguageServers servers,
    IExtensionFiles content,
    IEditorMaker maker,
    ITroubles troubles,
    IMessenger messenger) : IPartSource
{
    // WpfStudio has an undo list, a way to save, a list of entries, hover information and folding of its own.
    private static readonly Type[] s_replaced =
    [
        typeof(UndoHistoryRegistryImpl),
        typeof(TextBufferUndoManagerProvider),
        typeof(TextDocumentFactoryService),
        typeof(AsyncCompletionBroker),
        typeof(CompletionAvailabilityUtility),
        typeof(CompletionCommandHandler),
        typeof(QuickInfoTextViewCreationListener),
        typeof(OutliningManagerService),
        typeof(OutliningCommandHandler),
        typeof(BraceCompletionAdornmentServiceFactory)
    ];

    private static readonly Type[] s_own =
    [
        typeof(UndoHistories),
        typeof(UndoManagers),
        typeof(StandardKinds),
        typeof(EditorFormatMaps),
        typeof(ClassificationFormatMaps),
        typeof(ViewParts),
        typeof(ViewGuests),
        typeof(SessionParts),
        typeof(OpenTexts),
        typeof(TextKinds),
        typeof(TextFiles),
        typeof(EditorAdapters),
        typeof(EditorFactory),
        typeof(EditorOpener),
        typeof(GuestTexts),
        typeof(ErrorHandler),
        typeof(SilentLog),
        typeof(StandardWords),
        typeof(StandardGlyphs),
        typeof(SimpleErrors),
        typeof(SimpleMarkers),
        typeof(Indentations),
        typeof(SmartIndents),
        typeof(CodingConventions),
        typeof(CodeWordsProvider),
        typeof(ElementViews),
        typeof(ToolTipService),
        typeof(LanguageGuests),
        typeof(LanguageParts),
        typeof(LanguageClients),
        typeof(PairedBraces),
        typeof(ClosingBraceMarks),
        typeof(GuestCompletions),
        typeof(CompletionBroker),
        typeof(GuestHovers),
        typeof(OlderHoverSources),
        typeof(OlderHoverBroker),
        typeof(SessionServices),
        typeof(SessionStacks),
        typeof(SessionKeysProvider),
        typeof(ListBroker),
        typeof(SignatureBroker),
        typeof(ActionCategories),
        typeof(GuestActions),
        typeof(LightBulbBroker),
        typeof(RegionServices),
        typeof(Outlines),
        typeof(LensServices),
        typeof(LensCallbacks)
    ];

    /// <inheritdoc/>
    public IEnumerable<ComposablePartCatalog> Catalogs
    {
        get
        {
            var replaced = s_replaced.Select(type => type.FullName).ToHashSet();
            yield return new TypeCatalog(typeof(ITextBuffer).Assembly.GetTypes().Where(type => type is { IsClass: true, IsAbstract: false } && !replaced.Contains(type.FullName)));
            yield return new TypeCatalog(s_own);
        }
    }

    /// <inheritdoc/>
    public void Add(CompositionBatch batch)
    {
        batch.AddStandardDefinitions();
        batch.AddExportedValue(theme);
        batch.AddExportedValue(files);
        batch.AddExportedValue(documents);
        batch.AddExportedValue(projects);
        batch.AddExportedValue(router);
        batch.AddExportedValue(priority);
        batch.AddExportedValue(servers);
        batch.AddExportedValue(content);
        batch.AddExportedValue(maker);
        batch.AddExportedValue(troubles);
        batch.AddExportedValue(messenger);
    }
}
