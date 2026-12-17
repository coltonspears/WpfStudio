using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfStudio.Core.Inputs;

namespace WpfStudio.Database.ViewModels;

/// <summary>
/// The connection form's dropdowns: servers already known, and the databases of the server once it can be asked. Both
/// suggest and accept typing, and both fill only when their list is opened, never while a name is typed.
/// </summary>
public partial class ConnectionProfilesViewModel
{
    /// <summary>How long listing a server's databases may take before the list gives up and leaves the name to typing.</summary>
    public static readonly TimeSpan DatabaseListTimeout = TimeSpan.FromSeconds(10);

    private IReadOnlyList<string> _localDbInstances = [];
    private bool _localDbListed;
    /// <summary>The server and sign-in the database list was read for; another one needs the list read again.</summary>
    private string? _databasesListedFor;

    /// <summary>Saved connections' servers, the usual local servers and this user's LocalDB instances, for <see cref="Server"/>.</summary>
    public EditableChoices ServerChoices => field ??= new(() => Server, value => Server = value);
    /// <summary>The databases the server lets this sign-in open, for <see cref="DatabaseName"/>.</summary>
    public EditableChoices DatabaseChoices => field ??= new(() => DatabaseName, value => DatabaseName = value);
    /// <summary>What the database list is doing or why it is empty, shown under the box; empty when there is nothing to say.</summary>
    [ObservableProperty] public partial string DatabaseListStatus { get; private set; } = "";

    partial void OnServerChanged(string value) { ServerChoices.NotifyTextChanged(); ForgetDatabases(); }
    partial void OnDatabaseNameChanged(string value) => DatabaseChoices.NotifyTextChanged();
    partial void OnWindowsAuthenticationChanged(bool value) => ForgetDatabases();
    partial void OnUserNameChanged(string value) => ForgetDatabases();
    partial void OnPasswordChanged(string value) => ForgetDatabases();
    partial void OnTrustServerCertificateChanged(bool value) => ForgetDatabases();

    /// <summary>
    /// Fills the server list when it opens. The saved servers are offered at once; the LocalDB instances are asked for
    /// once, off the UI thread, and added when they arrive.
    /// </summary>
    [RelayCommand]
    private async Task LoadServersAsync(CancellationToken cancellationToken)
    {
        ServerChoices.Replace(SqlServerChoices.Servers(Profiles.Select(profile => profile.Server), _localDbInstances));
        if (_localDbListed || _database is null) return;
        _localDbListed = true;
        try { _localDbInstances = await Task.Run(() => _database.GetLocalDbInstancesAsync(cancellationToken), cancellationToken); }
        catch (OperationCanceledException) { _localDbListed = false; return; }
        catch (Exception exception) { _report("Could not list LocalDB instances: " + exception.Message); return; }
        ServerChoices.Replace(SqlServerChoices.Servers(Profiles.Select(profile => profile.Server), _localDbInstances));
    }

    /// <summary>
    /// Lists the server's databases when the database list opens: once per server and sign-in, cancelled when either
    /// changes, and given up after <see cref="DatabaseListTimeout"/>. A failure says why under the box; typing a name still works.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true)]
    private async Task LoadDatabasesAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Server)) { DatabaseListStatus = "Enter a server to list its databases."; return; }
        if (!WindowsAuthentication && string.IsNullOrWhiteSpace(UserName)) { DatabaseListStatus = "Enter the SQL login to list the server's databases."; return; }
        if (_database is null) return;
        string key = DatabaseListKey();
        if (_databasesListedFor == key) return;
        var profile = CurrentProfile();
        DatabaseListStatus = "Loading databases…";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(DatabaseListTimeout);
        try
        {
            var databases = await Task.Run(() => _database.GetDatabasesAsync(profile, deadline.Token), deadline.Token);
            // The form moved on to another server or sign-in while the list was read: this list is not for it.
            if (key != DatabaseListKey()) return;
            _databasesListedFor = key;
            DatabaseChoices.Replace([.. databases.Select(database => database.Name)]);
            DatabaseListStatus = databases.Count == 0 ? "This sign-in cannot open any database on the server. Type a name to try one." : "";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            if (key == DatabaseListKey()) DatabaseListStatus = $"The server did not answer within {DatabaseListTimeout.TotalSeconds:0} seconds. Check the server name, or type the database name.";
        }
        catch (OperationCanceledException) { if (key == DatabaseListKey()) DatabaseListStatus = ""; }
        catch (Exception exception)
        {
            if (key == DatabaseListKey()) DatabaseListStatus = "Could not list databases: " + exception.Message + " You can still type the name.";
        }
    }

    /// <summary>The server or sign-in changed: the databases listed were another server's, so the list is read again when next opened.</summary>
    private void ForgetDatabases()
    {
        if (_databasesListedFor is null && DatabaseListStatus.Length == 0 && !LoadDatabasesCommand.IsRunning) return;
        LoadDatabasesCommand.Cancel();
        _databasesListedFor = null;
        DatabaseListStatus = "";
        DatabaseChoices.Replace([]);
    }

    // The password is part of the key so that correcting it after a failed sign-in lets the list try again.
    private string DatabaseListKey() => string.Join('\n', Server.Trim(), WindowsAuthentication, WindowsAuthentication ? "" : UserName, WindowsAuthentication ? "" : Password, TrustServerCertificate);
}
