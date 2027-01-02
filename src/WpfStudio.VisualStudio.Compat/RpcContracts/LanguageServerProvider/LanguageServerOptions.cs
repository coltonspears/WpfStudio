using System.Runtime.Serialization;
using Newtonsoft.Json.Linq;

namespace Microsoft.VisualStudio.RpcContracts.LanguageServerProvider;

/// <summary>
/// What a language server is told at its start.
/// </summary>
[DataContract]
public class LanguageServerOptions
{
    public JToken InitializationOptions { get; set; }
}
