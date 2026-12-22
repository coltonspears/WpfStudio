using WpfStudio.App.Features.Resources;
using WpfStudio.Contracts;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Resx;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// The order in which a .resx table's refreshes finish. A refresh reads the open files on the UI thread, works on the pool and
/// shows its result on the UI thread again, and two can be on the way at once. Here a dispatcher that the test steps through
/// decides which result arrives first, so an order that a loaded machine reaches only now and then is reached every time.
/// </summary>
public sealed class ResxTableRefreshTests
{
    private const string NeutralText = """
        <?xml version="1.0" encoding="utf-8"?>
        <root>
          <resheader name="resmimetype">
            <value>text/microsoft-resx</value>
          </resheader>
          <data name="Greeting" xml:space="preserve">
            <value>Hello</value>
          </data>
        </root>
        """;

    [Fact]
    public async Task ARefreshThatReadTheFamilyBeforeALanguageWasAddedDoesNotTakeItsColumnAway()
    {
        var folder = Directory.CreateTempSubdirectory("WpfStudio-ResxTable-");
        try
        {
            var neutral = Path.Combine(folder.FullName, "Strings.resx");
            await File.WriteAllTextAsync(neutral, NeutralText);
            var dispatcher = new SteppedDispatcher();
            var host = new TableHost(dispatcher);
            host.Open(neutral, NeutralText);
            using var table = new ResxTableViewModel(host, neutral);

            // The first read: it is read on the UI thread, then shown there.
            table.IsActive = true;
            await dispatcher.RunInOrderAsync(2);
            Assert.Empty(table.Columns);

            // Add language opens the new file as a tab, which schedules a refresh that looks for the family's files in 100 ms,
            // and then reads the family itself at once. That read is held up while it looks for the strongly typed class.
            var describing = host.HoldClassDescriptions();
            host.Open(Path.Combine(folder.FullName, "Strings.fr.resx"), ResxEdits.EmptyCopy(ResxFile.Parse(NeutralText)));
            var accepted = table.RefreshAsync();
            await dispatcher.RunInOrderAsync(1);

            // The scheduled refresh reads the files while the first is still on its way.
            await dispatcher.RunInOrderAsync(1);
            describing.SetResult();

            // The first refresh shows its result, and the scheduled one arrives after it.
            await dispatcher.RunNewestFirstAsync(2);
            await accepted.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Contains(table.Columns, column => column.Culture == "fr");
            Assert.Empty(host.Faults);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Keeps what is sent to the UI thread until the test runs it, in the order the test chooses.</summary>
    private sealed class SteppedDispatcher : IUiDispatcher
    {
        private readonly Lock _gate = new();
        private readonly List<(Action Action, TaskCompletionSource Done)> _waiting = [];
        private TaskCompletionSource _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Post(Action action) => _ = InvokeAsync(action);

        public Task InvokeAsync(Action action, CancellationToken cancellationToken = default)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource arrived;
            lock (_gate)
            {
                _waiting.Add((action, done));
                arrived = _arrived;
                _arrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
            arrived.SetResult();
            return done.Task;
        }

        /// <summary>Runs the next <paramref name="count"/> pieces of work one at a time, each when it arrives.</summary>
        public async Task RunInOrderAsync(int count)
        {
            for (int i = 0; i < count; i++)
            {
                await WaitForAsync(1);
                Run(0);
            }
        }

        /// <summary>Waits until <paramref name="count"/> pieces of work are waiting, then runs the one that arrived last first.</summary>
        public async Task RunNewestFirstAsync(int count)
        {
            await WaitForAsync(count);
            lock (_gate)
                Assert.Equal(count, _waiting.Count);
            for (int i = count - 1; i >= 0; i--)
                Run(i);
        }

        private async Task WaitForAsync(int count)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (true)
            {
                Task arrived;
                lock (_gate)
                {
                    if (_waiting.Count >= count)
                        return;
                    arrived = _arrived.Task;
                }
                await arrived.WaitAsync(timeout.Token);
            }
        }

        private void Run(int index)
        {
            (Action Action, TaskCompletionSource Done) work;
            lock (_gate)
            {
                work = _waiting[index];
                _waiting.RemoveAt(index);
            }
            try
            {
                work.Action();
                work.Done.SetResult();
            }
            catch (Exception exception)
            {
                work.Done.SetException(exception);
            }
        }
    }

    /// <summary>A host with the documents the test opens as tabs. Looking for the strongly typed class can be held up.</summary>
    private sealed class TableHost(IUiDispatcher dispatcher) : IResxTableHost
    {
        private readonly Dictionary<string, DocumentState> _documents = new(StringComparer.OrdinalIgnoreCase);
        private volatile Task _describing = Task.CompletedTask;

        public List<Exception> Faults { get; } = [];
        public IUiDispatcher Dispatcher => dispatcher;
        public IUserDialogService Dialogs => throw new NotSupportedException();
        public IReadOnlyList<string> OpenDocumentPaths => [.. _documents.Keys];
        public event Action? DocumentsChanged;

        /// <summary>Opens a document in a tab, which tells the table that the tabs changed.</summary>
        public void Open(string path, string text)
        {
            _documents[path] = new DocumentState(path, text);
            DocumentsChanged?.Invoke();
        }

        /// <summary>Holds every look for the class from now on until the returned source is completed.</summary>
        public TaskCompletionSource HoldClassDescriptions()
        {
            var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _describing = hold.Task;
            return hold;
        }

        public DocumentState? FindDocument(string path) => _documents.GetValueOrDefault(path);

        public async Task<ResxClassInfo> DescribeClassAsync(string neutralPath, CancellationToken token)
        {
            await _describing.WaitAsync(token);
            return ResxClassInfo.Describe(neutralPath, null, null, null);
        }

        public void ReportStatus(string status)
        {
        }

        public void ReportFault(Exception fault)
        {
            lock (Faults)
                Faults.Add(fault);
        }

        public Task GuardAsync(Func<Task> action) => action();
        public Task<DocumentState> OpenForEditingAsync(string path) => throw new NotSupportedException();
        public DocumentState CreateDocument(string path, string text) => throw new NotSupportedException();
        public Task CreateClassAsync(string neutralPath, bool isPublic) => throw new NotSupportedException();
        public Task<bool> RenameGeneratedPropertyAsync(ResxClassInfo info, string property, string newName) => throw new NotSupportedException();
        public Task RemoveLanguageAsync(ResxCultureFile file) => throw new NotSupportedException();
    }
}
