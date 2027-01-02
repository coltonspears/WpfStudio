using System;

namespace Microsoft.VisualStudio.Shell.TableManager
{
    /// <summary>
    /// What found an error.
    /// </summary>
    [Flags]
    public enum ErrorSource
    {
        Build = 1,
        Other = 2
    }
}
