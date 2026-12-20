using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using WpfStudio.Core.Inputs;
using WpfStudio.Database.Models;
using WpfStudio.Database.Services;

namespace WpfStudio.Database.ViewModels;

/// <summary>The saved connections and the form that edits them. The form is also what a query runs against.</summary>
public partial class ConnectionProfilesViewModel : ObservableObject
{
    /// <summary>How long listing a server's databases may take before the list gives up and leaves the name to typing.</summary>
    public static readonly TimeSpan DatabaseListTimeout = TimeSpan.FromSeconds(10);

    private readonly IConnectionProfileStore _profiles;
    private readonly Action<string> _report;
    private readonly IMessenger _messenger;

    /// <summary>Asked for the server's databases and LocalDB instances that the dropdowns offer; without it they offer saved servers only.</summary>
    private readonly IDatabaseService? _database;

    private IReadOnlyList<string> _localDbInstances = [];
    private bool _localDbListed;

    /// <summary>The server and sign-in the database list was read for; another one needs the list read again.</summary>
    private string? _databasesListedFor;

    public ConnectionProfilesViewModel(
        IConnectionProfileStore profiles,
        Action<string> report,
        IDatabaseService? database = null,
        IMessenger? messenger = null)
    {
        _profiles = profiles;
        _report = report;
        _database = database;
        _messenger = messenger ?? new WeakReferenceMessenger();
    }

    public ObservableCollection<ConnectionProfile> Profiles { get; } = [];

    /// <summary>Saved connections' servers, the usual local servers and this user's LocalDB instances, for <see cref="Server"/>.</summary>
    public EditableChoices ServerChoices => field ??= new(() => Server, value => Server = value);

    /// <summary>The databases the server lets this sign-in open, for <see cref="DatabaseName"/>.</summary>
    public EditableChoices DatabaseChoices => field ??= new(() => DatabaseName, value => DatabaseName = value);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteProfileCommand))]
    public partial ConnectionProfile? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial string ProfileName { get; set; } = "Local SQL Server";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveTarget))]
    public partial string Server { get; set; } = "localhost";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveTarget))]
    public partial string DatabaseName { get; set; } = "master";

    [ObservableProperty]
    public partial bool WindowsAuthentication { get; set; } = true;

    [ObservableProperty]
    public partial string UserName { get; set; } = "";

    [ObservableProperty]
    public partial string Password { get; set; } = "";

    [ObservableProperty]
    public partial bool RememberPassword { get; set; }

    [ObservableProperty]
    public partial bool TrustServerCertificate { get; set; }

    /// <summary>What the database list is doing or why it is empty, shown under the box; empty when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string DatabaseListStatus { get; private set; } = "";

    public string ActiveTarget => $"{Server}  /  {DatabaseName}";

    partial void OnSelectedProfileChanged(ConnectionProfile? value)
    {
        if (value is null)
        {
            return;
        }

        ProfileName = value.Name;
        Server = value.Server;
        DatabaseName = value.Database;
        WindowsAuthentication = value.WindowsAuthentication;
        UserName = value.UserName;
        Password = _profiles.UnlockPassword(value);
        RememberPassword = value.RememberPassword;
        TrustServerCertificate = value.TrustServerCertificate;
        _messenger.Send(new ConnectionChangedMessage(this, value));
    }

    partial void OnServerChanged(string value)
    {
        ServerChoices.NotifyTextChanged();
        ForgetDatabases();
    }

    partial void OnDatabaseNameChanged(string value)
    {
        DatabaseChoices.NotifyTextChanged();
    }

    partial void OnWindowsAuthenticationChanged(bool value)
    {
        ForgetDatabases();
    }

    partial void OnUserNameChanged(string value)
    {
        ForgetDatabases();
    }

    partial void OnPasswordChanged(string value)
    {
        ForgetDatabases();
    }

    partial void OnTrustServerCertificateChanged(bool value)
    {
        ForgetDatabases();
    }

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            foreach (ConnectionProfile profile in await _profiles.LoadAsync(cancellationToken))
            {
                Profiles.Add(profile);
            }

            SelectedProfile = Profiles.FirstOrDefault();
        }
        catch (Exception exception)
        {
            _report("Could not load saved connections: " + exception.Message);
        }
    }

    [RelayCommand]
    private void NewProfile()
    {
        SelectedProfile = null;
        ProfileName = "New connection";
        Server = "localhost";
        DatabaseName = "master";
        WindowsAuthentication = true;
        UserName = "";
        Password = "";
        RememberPassword = false;
        TrustServerCertificate = false;
        _messenger.Send(new ConnectionChangedMessage(this, null));
    }

    [RelayCommand]
    private async Task SaveProfileAsync(CancellationToken cancellationToken)
    {
        try
        {
            ConnectionProfile profile = CurrentProfile();
            if (string.IsNullOrWhiteSpace(profile.Name))
            {
                throw new ArgumentException("Enter a connection name.");
            }

            _ = SqlDatabaseService.BuildConnectionString(profile);
            List<ConnectionProfile> updated = Profiles.Where(item => item.Id != profile.Id).Append(profile).ToList();
            await _profiles.SaveAsync(updated, cancellationToken);
            Profiles.Clear();
            foreach (ConnectionProfile item in updated)
            {
                Profiles.Add(item);
            }

            SelectedProfile = profile;
            _report("Connection saved. Password is protected for this Windows user when Remember is enabled.");
        }
        catch (Exception exception)
        {
            _report(exception.Message);
        }
    }

    private bool CanDeleteProfile() => SelectedProfile is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteProfile))]
    private async Task DeleteProfileAsync(CancellationToken cancellationToken)
    {
        if (SelectedProfile is null)
        {
            return;
        }

        try
        {
            var remaining = Profiles.Where(profile => profile.Id != SelectedProfile.Id).ToList();
            await _profiles.SaveAsync(remaining, cancellationToken);
            Profiles.Clear();
            foreach (ConnectionProfile profile in remaining)
            {
                Profiles.Add(profile);
            }

            SelectedProfile = remaining.FirstOrDefault();
            _report("Saved connection removed.");
        }
        catch (Exception exception)
        {
            _report(exception.Message);
        }
    }

    public ConnectionProfile CurrentProfile() => new()
    {
        Id = SelectedProfile?.Id ?? Guid.NewGuid(),
        Name = ProfileName,
        Server = Server,
        Database = DatabaseName,
        WindowsAuthentication = WindowsAuthentication,
        UserName = UserName,
        Password = Password,
        RememberPassword = RememberPassword,
        TrustServerCertificate = TrustServerCertificate,
    };

    /// <summary>Points the form at the server a schema tree came from. The database is the caller's choice.</summary>
    public void UseServerOf(ConnectionProfile source)
    {
        Server = source.Server;
        WindowsAuthentication = source.WindowsAuthentication;
        UserName = source.UserName;
        Password = source.Password;
        TrustServerCertificate = source.TrustServerCertificate;
    }

    /// <summary>
    /// Fills the server list when it opens. The saved servers are offered at once; the LocalDB instances are asked for
    /// once, off the UI thread, and added when they arrive.
    /// </summary>
    [RelayCommand]
    private async Task LoadServersAsync(CancellationToken cancellationToken)
    {
        ServerChoices.Replace(SqlServerChoices.Servers(Profiles.Select(profile => profile.Server), _localDbInstances));
        if (_localDbListed || _database is null)
        {
            return;
        }

        _localDbListed = true;
        try
        {
            _localDbInstances = await Task.Run(() => _database.GetLocalDbInstancesAsync(cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _localDbListed = false;
            return;
        }
        catch (Exception exception)
        {
            _report("Could not list LocalDB instances: " + exception.Message);
            return;
        }

        ServerChoices.Replace(SqlServerChoices.Servers(Profiles.Select(profile => profile.Server), _localDbInstances));
    }

    /// <summary>
    /// Lists the server's databases when the database list opens: once per server and sign-in, cancelled when either
    /// changes, and given up after <see cref="DatabaseListTimeout"/>. A failure says why under the box; typing a name still works.
    /// </summary>
    [RelayCommand(IncludeCancelCommand = true)]
    private async Task LoadDatabasesAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(Server))
        {
            DatabaseListStatus = "Enter a server to list its databases.";
            return;
        }

        if (!WindowsAuthentication && string.IsNullOrWhiteSpace(UserName))
        {
            DatabaseListStatus = "Enter the SQL login to list the server's databases.";
            return;
        }

        if (_database is null)
        {
            return;
        }

        string key = DatabaseListKey();
        if (_databasesListedFor == key)
        {
            return;
        }

        var profile = CurrentProfile();
        DatabaseListStatus = "Loading databases…";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(DatabaseListTimeout);
        try
        {
            var databases = await Task.Run(() => _database.GetDatabasesAsync(profile, deadline.Token), deadline.Token);
            // The form moved on to another server or sign-in while the list was read: this list is not for it.
            if (key != DatabaseListKey())
            {
                return;
            }

            _databasesListedFor = key;
            DatabaseChoices.Replace([.. databases.Select(database => database.Name)]);
            DatabaseListStatus = databases.Count == 0
                ? "This sign-in cannot open any database on the server. Type a name to try one."
                : "";
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            if (key == DatabaseListKey())
            {
                DatabaseListStatus = $"The server did not answer within {DatabaseListTimeout.TotalSeconds:0} seconds. Check the server name, or type the database name.";
            }
        }
        catch (OperationCanceledException)
        {
            if (key == DatabaseListKey())
            {
                DatabaseListStatus = "";
            }
        }
        catch (Exception exception)
        {
            if (key == DatabaseListKey())
            {
                DatabaseListStatus = "Could not list databases: " + exception.Message + " You can still type the name.";
            }
        }
    }

    /// <summary>The server or sign-in changed: the databases listed were another server's, so the list is read again when next opened.</summary>
    private void ForgetDatabases()
    {
        if (_databasesListedFor is null && DatabaseListStatus.Length == 0 && !LoadDatabasesCommand.IsRunning)
        {
            return;
        }

        LoadDatabasesCommand.Cancel();
        _databasesListedFor = null;
        DatabaseListStatus = "";
        DatabaseChoices.Replace([]);
    }

    // The password is part of the key so that correcting it after a failed sign-in lets the list try again.
    private string DatabaseListKey() => string.Join(
        '\n',
        Server.Trim(),
        WindowsAuthentication,
        WindowsAuthentication ? "" : UserName,
        WindowsAuthentication ? "" : Password,
        TrustServerCertificate);
}
