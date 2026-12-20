using WpfStudio.Database.Models;
using WpfStudio.Database.ViewModels;

namespace WpfStudio.Database;

/// <summary>Published when the connection form switches to a saved profile or to a new connection (null).</summary>
public sealed record ConnectionChangedMessage(ConnectionProfilesViewModel Source, ConnectionProfile? Profile);
