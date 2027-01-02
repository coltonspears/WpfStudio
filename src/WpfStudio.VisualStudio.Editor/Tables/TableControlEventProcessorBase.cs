using System.Windows;
using System.Windows.Input;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// A handler for the entries of a table that does nothing by itself.
    /// </summary>
    [Support(ApiSupport.Unsupported, "Problems of extensions stand in WpfStudio's own pane, which handles clicks and keys itself.")]
    public abstract class TableControlEventProcessorBase : ITableControlEventProcessor
    {
        public virtual void KeyDown(KeyEventArgs args)
        {
        }

        public virtual void KeyUp(KeyEventArgs args)
        {
        }

        public virtual void PreviewKeyDown(KeyEventArgs args)
        {
        }

        public virtual void PreviewKeyUp(KeyEventArgs args)
        {
        }

        public virtual void PreprocessDragEnter(ITableEntryHandle entry, DragEventArgs e)
        {
        }

        public virtual void PostprocessDragEnter(ITableEntryHandle entry, DragEventArgs e)
        {
        }

        public virtual void PreprocessDragLeave(ITableEntryHandle entry, DragEventArgs e)
        {
        }

        public virtual void PostprocessDragLeave(ITableEntryHandle entry, DragEventArgs e)
        {
        }

        public virtual void PreprocessDragOver(ITableEntryHandle entry, DragEventArgs e)
        {
        }

        public virtual void PostprocessDragOver(ITableEntryHandle entry, DragEventArgs e)
        {
        }

        public virtual void PreprocessDrop(ITableEntryHandle entry, DragEventArgs e)
        {
        }

        public virtual void PostprocessDrop(ITableEntryHandle entry, DragEventArgs e)
        {
        }

        public virtual void PreprocessGiveFeedback(ITableEntryHandle entry, GiveFeedbackEventArgs e)
        {
        }

        public virtual void PostprocessGiveFeedback(ITableEntryHandle entry, GiveFeedbackEventArgs e)
        {
        }

        public virtual void PreprocessMouseDown(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PostprocessMouseDown(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PreprocessMouseUp(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PostprocessMouseUp(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PreprocessMouseLeftButtonDown(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PostprocessMouseLeftButtonDown(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PreprocessMouseLeftButtonUp(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PostprocessMouseLeftButtonUp(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PreprocessMouseRightButtonDown(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PostprocessMouseRightButtonDown(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PreprocessMouseRightButtonUp(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PostprocessMouseRightButtonUp(ITableEntryHandle entry, MouseButtonEventArgs e)
        {
        }

        public virtual void PreprocessMouseEnter(ITableEntryHandle entry, MouseEventArgs e)
        {
        }

        public virtual void PostprocessMouseEnter(ITableEntryHandle entry, MouseEventArgs e)
        {
        }

        public virtual void PreprocessMouseLeave(ITableEntryHandle entry, MouseEventArgs e)
        {
        }

        public virtual void PostprocessMouseLeave(ITableEntryHandle entry, MouseEventArgs e)
        {
        }

        public virtual void PreprocessMouseMove(ITableEntryHandle entry, MouseEventArgs e)
        {
        }

        public virtual void PostprocessMouseMove(ITableEntryHandle entry, MouseEventArgs e)
        {
        }

        public virtual void PreprocessMouseWheel(ITableEntryHandle entry, MouseWheelEventArgs e)
        {
        }

        public virtual void PostprocessMouseWheel(ITableEntryHandle entry, MouseWheelEventArgs e)
        {
        }

        public virtual void PreprocessNavigate(ITableEntryHandle entry, TableEntryNavigateEventArgs e)
        {
        }

        public virtual void PostprocessNavigate(ITableEntryHandle entry, TableEntryNavigateEventArgs e)
        {
        }

        public virtual void PreprocessNavigateToHelp(ITableEntryHandle entry, TableEntryEventArgs e)
        {
        }

        public virtual void PostprocessNavigateToHelp(ITableEntryHandle entry, TableEntryEventArgs e)
        {
        }

        public virtual void PreprocessQueryContinueDrag(ITableEntryHandle entry, QueryContinueDragEventArgs e)
        {
        }

        public virtual void PostprocessQueryContinueDrag(ITableEntryHandle entry, QueryContinueDragEventArgs e)
        {
        }
    }
}
