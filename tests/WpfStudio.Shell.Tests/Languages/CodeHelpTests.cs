using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.App.Features.Extensions.Languages;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensibility.Languages;
using WpfStudio.Extensibility.Languages.Actions;
using WpfStudio.Extensibility.Languages.Completion;

namespace WpfStudio.Shell.Tests.Languages;

/// <summary>
/// How answers of several extensions are joined.
/// </summary>
public sealed class CodeHelpTests
{
    private static readonly CodePlace s_place = new("a.toy", 0);

    private readonly WeakReferenceMessenger _messenger = new();
    private readonly List<string> _troubles = [];

    public CodeHelpTests() => _messenger.Register<ExtensionTroubleMessage>(this, (_, trouble) => _troubles.Add(trouble.Error.Message));

    [Fact]
    public async Task NobodyIsAskedBeforeExtensionsRun()
    {
        var language = new ScriptedLanguage
        {
            Describe = () => Task.FromResult<IReadOnlyList<object>>(["text"])
        };
        var helpers = new Lazy<CodeHelpers>(() => language.Alone);
        var help = new CodeHelp(helpers, _messenger);

        Assert.Empty(await help.DescribeAsync(s_place));
        Assert.False(helpers.IsValueCreated);

        help.Begin();
        Assert.Equal(["text"], await help.DescribeAsync(s_place));
    }

    [Fact]
    public async Task FailureOfOneLeavesTheOthers()
    {
        var broken = new ScriptedLanguage
        {
            Describe = () => throw new InvalidOperationException("No idea")
        };
        var working = new ScriptedLanguage
        {
            Describe = () => Task.FromResult<IReadOnlyList<object>>(["text"])
        };
        var help = Begin(CodeHelpers.None with { Hovers = [broken, working] });

        Assert.Equal(["text"], await help.DescribeAsync(s_place));
        Assert.Equal(["No idea"], _troubles);
    }

    [Fact]
    public async Task FixesComeFirst()
    {
        var help = Begin(CodeHelpers.None with { Actions = [new OneAction(CodeActionKind.Refactoring), new OneAction(CodeActionKind.Fix)] });

        Assert.Equal(CodeActionKind.Fix, await help.ProbeActionsAsync(s_place));
        Assert.Equal([CodeActionKind.Fix, CodeActionKind.Refactoring], (await help.FindActionsAsync(s_place)).Select(action => action.Kind));
    }

    [Fact]
    public async Task LateOffersAreTurnedDown()
    {
        var offering = new SlowOffer();
        var help = Begin(CodeHelpers.None with { Completions = [offering] });
        using var stop = new CancellationTokenSource();

        var search = help.CompleteAsync(s_place, null, stop.Token);
        await stop.CancelAsync();
        Assert.Empty(await search);
        Assert.False(offering.Gone.IsCompleted);
        offering.Answer();

        await offering.Gone.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Empty(_troubles);
    }

    private CodeHelp Begin(CodeHelpers helpers)
    {
        var help = new CodeHelp(new Lazy<CodeHelpers>(helpers), _messenger);
        help.Begin();

        return help;
    }

    private sealed class OneAction(CodeActionKind kind) : IActionHelper
    {
        public Task<CodeActionKind?> ProbeAsync(CodePlace place, CancellationToken cancellationToken = default) => Task.FromResult<CodeActionKind?>(kind);

        public Task<IReadOnlyList<CodeAction>> FindAsync(CodePlace place, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CodeAction>>([new CodeAction(kind.ToString(), kind, _ => Task.CompletedTask)]);
    }

    private sealed class SlowOffer : ICompletionHelper, ICompletionListener
    {
        private readonly TaskCompletionSource<CompletionOffer?> _offer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Gone => _gone.Task;

        public void Answer() => _offer.SetResult(new CompletionOffer(0, 0, []) { Listener = this });

        public bool Begins(CodePlace place, char typed) => true;

        public Task<CompletionOffer?> CompleteAsync(CodePlace place, char? typed, CancellationToken cancellationToken = default) => _offer.Task;

        public void OnShown(IShownCompletion list)
        {
            // It never is.
        }

        public void OnGone() => _gone.SetResult();
    }
}
