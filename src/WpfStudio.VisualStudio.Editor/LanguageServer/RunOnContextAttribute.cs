using System;
using System.ComponentModel.Composition;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.LanguageServer.Client
{
    /// <summary>
    /// Says in which kind of session a server runs.
    /// </summary>
    [MetadataAttribute]
    [AttributeUsage(AttributeTargets.Class)]
    [Support(ApiSupport.Partial, "WpfStudio has no shared sessions, so the server always runs.")]
    public class RunOnContextAttribute : Attribute
    {
        public RunOnContextAttribute(RunningContext context)
        {
            RunOnContext = context;
        }

        public RunningContext RunOnContext { get; }
    }
}
