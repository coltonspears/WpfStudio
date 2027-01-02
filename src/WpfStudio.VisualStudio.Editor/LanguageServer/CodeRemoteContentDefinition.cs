namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// The names of the kinds of text that extensions base theirs on. An extension has the values in itself, and any name is good as a base.
    /// </summary>
    public static class CodeRemoteContentDefinition
    {
        public const string CodeRemoteBaseTypeName = "code-languageserver-base";

        public const string CodeRemoteContentTypeName = "code-languageserver-preview";
    }
}
