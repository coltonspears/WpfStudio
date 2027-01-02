using Microsoft.VisualStudio.Utilities;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// For which files a server is.
    /// </summary>
    public interface ILanguageClientMetadata : IContentTypeMetadata
    {
        string ClientName { get; }
    }
}
