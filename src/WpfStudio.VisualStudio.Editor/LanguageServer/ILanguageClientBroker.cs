using System.Threading.Tasks;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// Takes servers that aren't exported.
    /// </summary>
    public interface ILanguageClientBroker
    {
        Task LoadAsync(ILanguageClientMetadata metadata, ILanguageClient client);
    }
}
