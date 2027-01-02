namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// What the user is told when a server doesn't start.
    /// </summary>
    public class InitializationFailureContext
    {
        public string FailureMessage { get; set; }
    }
}
