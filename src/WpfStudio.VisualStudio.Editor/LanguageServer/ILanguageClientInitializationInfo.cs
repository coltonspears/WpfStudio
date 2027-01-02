using System;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// How the start of a server went.
    /// </summary>
    public interface ILanguageClientInitializationInfo
    {
        Exception InitializationException { get; }

        bool IsInitialized { get; }

        InitializationStatus Status { get; }

        string StatusMessage { get; }
    }
}
