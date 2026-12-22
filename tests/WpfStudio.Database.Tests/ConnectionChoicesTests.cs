using WpfStudio.Database.Models;
using WpfStudio.Database.ViewModels;

namespace WpfStudio.Database.Tests;

public sealed class ConnectionChoicesTests
{
    [Fact]
    public async Task TheServerListOffersSavedServersAndLocalDbInstances()
    {
        var model = new ConnectionProfilesViewModel(new OneProfileStore(), _ => { }, new ScriptedDatabase { LocalDb = ["MSSQLLocalDB", "Team"] });
        await model.LoadAsync(CancellationToken.None);

        await model.LoadServersCommand.ExecuteAsync(null);

        Assert.Equal(["sql.example.test", "localhost", @".\SQLEXPRESS", @"(localdb)\MSSQLLocalDB", @"(localdb)\Team"], model.ServerChoices.Items);
        Assert.Equal("sql.example.test", model.Server);
    }

    [Fact]
    public async Task DatabasesAreListedOncePerServerAndSignInAndTheTypedNameIsKept()
    {
        var database = new ScriptedDatabase();
        var model = new ConnectionProfilesViewModel(new OneProfileStore(), _ => { }, database) { Server = "one", DatabaseName = "Typed" };

        await model.LoadDatabasesCommand.ExecuteAsync(null);
        Assert.Equal(["master", "one-db"], model.DatabaseChoices.Items);
        Assert.Equal("Typed", model.DatabaseName);
        Assert.Equal("", model.DatabaseListStatus);
        await model.LoadDatabasesCommand.ExecuteAsync(null);
        Assert.Equal(1, database.DatabaseLists);

        model.Server = "two";
        Assert.Empty(model.DatabaseChoices.Items);
        await model.LoadDatabasesCommand.ExecuteAsync(null);
        Assert.Equal(["master", "two-db"], model.DatabaseChoices.Items);
        Assert.Equal(2, database.DatabaseLists);
    }

    [Fact]
    public async Task AFailureSaysWhyAndASignInWithoutALoginIsNotTried()
    {
        var database = new ScriptedDatabase { Failure = new InvalidOperationException("Login failed.") };
        var model = new ConnectionProfilesViewModel(new OneProfileStore(), _ => { }, database) { Server = "one", DatabaseName = "Typed" };

        await model.LoadDatabasesCommand.ExecuteAsync(null);
        Assert.Contains("Login failed.", model.DatabaseListStatus);
        Assert.Empty(model.DatabaseChoices.Items);
        Assert.Equal("Typed", model.DatabaseName);

        model.WindowsAuthentication = false;
        Assert.Equal("", model.DatabaseListStatus);
        await model.LoadDatabasesCommand.ExecuteAsync(null);
        Assert.Contains("SQL login", model.DatabaseListStatus);
        Assert.Equal(1, database.DatabaseLists);
    }

    [Fact]
    public async Task AListReadForAnotherServerIsNotShown()
    {
        var database = new ScriptedDatabase { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var model = new ConnectionProfilesViewModel(new OneProfileStore(), _ => { }, database) { Server = "one" };

        Task loading = model.LoadDatabasesCommand.ExecuteAsync(null);
        Assert.Equal("Loading databases…", model.DatabaseListStatus);
        model.Server = "two";
        database.Gate.SetResult();
        await loading;

        Assert.Empty(model.DatabaseChoices.Items);
        Assert.Equal("", model.DatabaseListStatus);
    }

    private sealed class OneProfileStore : IConnectionProfileStore
    {
        public Task<IReadOnlyList<ConnectionProfile>> LoadAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ConnectionProfile>>([new ConnectionProfile { Name = "Shared", Server = "sql.example.test", Database = "Orders" }]);

        public Task SaveAsync(IReadOnlyList<ConnectionProfile> profiles, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class ScriptedDatabase : IDatabaseService
    {
        public IReadOnlyList<string> LocalDb { get; init; } = [];
        public Exception? Failure { get; init; }
        public TaskCompletionSource? Gate { get; init; }
        public int DatabaseLists;

        public async Task<IReadOnlyList<SchemaItem>> GetDatabasesAsync(ConnectionProfile profile, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref DatabaseLists);
            if (Gate is { } gate) await gate.Task.WaitAsync(cancellationToken);
            if (Failure is { } failure) throw failure;
            return [new("master", SchemaNodeKind.Database, "master"), new(profile.Server + "-db", SchemaNodeKind.Database, profile.Server + "-db")];
        }

        public Task<IReadOnlyList<string>> GetLocalDbInstancesAsync(CancellationToken cancellationToken) => Task.FromResult(LocalDb);
        public Task<IReadOnlyList<SchemaItem>> GetChildrenAsync(ConnectionProfile profile, SchemaItem parent, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SchemaItem>>([]);
        public Task<string> GetDefinitionAsync(ConnectionProfile profile, SchemaItem item, CancellationToken cancellationToken) => Task.FromResult("");
        public Task<QueryExecutionResult> ExecuteAsync(ConnectionProfile profile, string sql, int startLine, CancellationToken cancellationToken) => Task.FromResult(new QueryExecutionResult([], [], TimeSpan.Zero));
    }
}
