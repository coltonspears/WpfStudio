namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Says how the place of an entry is to be opened.
    /// </summary>
    public class TableEntryNavigateEventArgs : TableEntryEventArgs
    {
        public TableEntryNavigateEventArgs(bool isPreview)
            : this(isPreview, shouldActivate: true)
        {
        }

        public TableEntryNavigateEventArgs(bool isPreview, bool shouldActivate)
        {
            IsPreview = isPreview;
            ShouldActivate = shouldActivate;
        }

        public bool IsPreview { get; }

        public bool ShouldActivate { get; }
    }
}
