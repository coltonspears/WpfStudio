using System;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Says whether what the user did with an entry has been handled.
    /// </summary>
    public class TableEntryEventArgs : EventArgs
    {
        public bool Handled { get; set; }
    }
}
