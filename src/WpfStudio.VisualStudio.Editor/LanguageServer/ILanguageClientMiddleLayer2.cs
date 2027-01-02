using System;
using System.Threading.Tasks;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// Sees messages on their way, in the form that it prefers.
    /// </summary>
    [Support(ApiSupport.Partial, "Messages only pass through it when it takes them as JToken.")]
    public interface ILanguageClientMiddleLayer2<T>
    {
        bool CanHandle(string methodName);

        Task HandleNotificationAsync(string methodName, T methodParam, Func<T, Task> sendNotification);

        Task<T> HandleRequestAsync(string methodName, T methodParam, Func<T, Task<T>> sendRequest);
    }
}
