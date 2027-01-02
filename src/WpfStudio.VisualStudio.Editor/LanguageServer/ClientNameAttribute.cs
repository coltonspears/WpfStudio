using System;
using System.ComponentModel.Composition;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// Ties parts to a certain server.
    /// </summary>
    [MetadataAttribute]
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Field | AttributeTargets.Method | AttributeTargets.Property)]
    public class ClientNameAttribute : Attribute
    {
        public ClientNameAttribute(string clientName)
        {
            ClientName = clientName;
        }

        public string ClientName { get; }
    }
}
