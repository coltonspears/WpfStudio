using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Threading;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// Starts a language server.
    /// </summary>
    public interface ILanguageClient
    {
        event AsyncEventHandler<EventArgs> StartAsync;

        event AsyncEventHandler<EventArgs> StopAsync;

        string Name { get; }

        IEnumerable<string> ConfigurationSections { get; }

        object InitializationOptions { get; }

        IEnumerable<string> FilesToWatch { get; }

        // This and the two below came at different times, so an extension has some of them only.
        bool ShowNotificationOnInitializeFailed => true;

        Task<Connection> ActivateAsync(CancellationToken token);

        Task OnLoadedAsync();

        Task OnServerInitializedAsync();

        Task OnServerInitializeFailedAsync(Exception e) => Task.CompletedTask;

        async Task<InitializationFailureContext> OnServerInitializeFailedAsync(ILanguageClientInitializationInfo initializationState)
        {
            await OnServerInitializeFailedAsync(initializationState.InitializationException);

            return null;
        }
    }
}
