using System;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// Sees messages on their way.
    /// </summary>
    public interface ILanguageClientMiddleLayer
    {
        bool CanHandle(string methodName);

        Task HandleNotificationAsync(string methodName, JToken methodParam, Func<JToken, Task> sendNotification);

        Task<JToken> HandleRequestAsync(string methodName, JToken methodParam, Func<JToken, Task<JToken>> sendRequest);
    }
}
