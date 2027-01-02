using System.Threading.Tasks;
using StreamJsonRpc;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// Has messages of its own for its server.
    /// </summary>
    public interface ILanguageClientCustomMessage2
    {
        object MiddleLayer { get; }

        object CustomMessageTarget { get; }

        Task AttachForCustomMessageAsync(JsonRpc rpc);
    }
}
