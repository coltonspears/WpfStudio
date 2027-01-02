using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Language.CodeCleanUp;
using Microsoft.VisualStudio.Language.Intellisense;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Differencing;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Text.Formatting;
using Microsoft.VisualStudio.Text.IncrementalSearch;
using WpfStudio.Extensions.Analysis;

// Parts of the editor that are here so that an extension can be loaded, and that WpfStudio doesn't answer or ask for.
[assembly: TypeSupport(typeof(IPeekBroker), ApiSupport.Unsupported, "Extensions can't open the peek window.")]
[assembly: TypeSupport(typeof(IPeekResultFactory), ApiSupport.Unsupported, "Extensions can't open the peek window.")]
[assembly: TypeSupport(typeof(IPeekableItemSourceProvider), ApiSupport.Unsupported, "WpfStudio's peek window shows only its own results.")]
[assembly: TypeSupport(typeof(INavigableSymbolSourceProvider), ApiSupport.Unsupported, "Ctrl+click goes only where WpfStudio itself finds a definition.")]
[assembly: TypeSupport(typeof(IRtfBuilderService), ApiSupport.Unsupported, "Text can't be copied with its colours.")]
[assembly: TypeSupport(typeof(IScrollMapFactoryService), ApiSupport.Unsupported, "Extensions can't draw on the scroll bar.")]
[assembly: TypeSupport(typeof(IVerticalScrollBar), ApiSupport.Unsupported, "Extensions can't draw on the scroll bar.")]
[assembly: TypeSupport(typeof(IDifferenceBufferFactoryService), ApiSupport.Unsupported, "Extensions can't show a comparison of their own.")]
[assembly: TypeSupport(typeof(ILineTransformSourceProvider), ApiSupport.Unsupported, "Lines keep their height.")]
[assembly: TypeSupport(typeof(ITextViewModelProvider), ApiSupport.Unsupported, "An editor always shows the whole text.")]
[assembly: TypeSupport(typeof(IBlockContextProvider), ApiSupport.Unsupported, "WpfStudio draws the guides of code blocks itself.")]
[assembly: TypeSupport(typeof(IStructureContextSourceProvider), ApiSupport.Unsupported, "WpfStudio draws the guides of code blocks itself.")]
[assembly: TypeSupport(typeof(ICodeCleanUpFixer), ApiSupport.Unsupported, "WpfStudio's code clean-up has no steps of extensions.")]
[assembly: TypeSupport(typeof(IToolTipProviderFactory), ApiSupport.Unsupported, "The older way to show tooltips isn't there.")]
[assembly: TypeSupport(typeof(IToolTipPresenterFactory), ApiSupport.Unsupported, "Tooltips always look like WpfStudio's own.")]
[assembly: TypeSupport(typeof(ITextAndAdornmentSequencerFactoryService), ApiSupport.Unsupported, "The editor lays out its lines itself.")]
[assembly: TypeSupport(typeof(IIncrementalSearchFactoryService), ApiSupport.Unsupported, "Extensions can't drive the search in a file.")]
[assembly: TypeSupport(typeof(ICommonEditorAssetServiceFactory), ApiSupport.Unsupported, "Extensions can't ask for the colours and lists of TextMate grammars.")]
