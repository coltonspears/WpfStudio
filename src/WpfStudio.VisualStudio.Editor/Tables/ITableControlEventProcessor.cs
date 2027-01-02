using System.Windows;
using System.Windows.Input;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Follows what the user does with the entries of a table.
    /// </summary>
    [Support(ApiSupport.Unsupported, "Problems of extensions stand in WpfStudio's own pane, which handles clicks and keys itself.")]
    public interface ITableControlEventProcessor
    {
        void KeyDown(KeyEventArgs args);

        void KeyUp(KeyEventArgs args);

        void PreviewKeyDown(KeyEventArgs args);

        void PreviewKeyUp(KeyEventArgs args);

        void PreprocessDragEnter(ITableEntryHandle entry, DragEventArgs e);

        void PostprocessDragEnter(ITableEntryHandle entry, DragEventArgs e);

        void PreprocessDragLeave(ITableEntryHandle entry, DragEventArgs e);

        void PostprocessDragLeave(ITableEntryHandle entry, DragEventArgs e);

        void PreprocessDragOver(ITableEntryHandle entry, DragEventArgs e);

        void PostprocessDragOver(ITableEntryHandle entry, DragEventArgs e);

        void PreprocessDrop(ITableEntryHandle entry, DragEventArgs e);

        void PostprocessDrop(ITableEntryHandle entry, DragEventArgs e);

        void PreprocessGiveFeedback(ITableEntryHandle entry, GiveFeedbackEventArgs e);

        void PostprocessGiveFeedback(ITableEntryHandle entry, GiveFeedbackEventArgs e);

        void PreprocessMouseDown(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PostprocessMouseDown(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PreprocessMouseUp(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PostprocessMouseUp(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PreprocessMouseLeftButtonDown(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PostprocessMouseLeftButtonDown(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PreprocessMouseLeftButtonUp(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PostprocessMouseLeftButtonUp(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PreprocessMouseRightButtonDown(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PostprocessMouseRightButtonDown(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PreprocessMouseRightButtonUp(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PostprocessMouseRightButtonUp(ITableEntryHandle entry, MouseButtonEventArgs e);

        void PreprocessMouseEnter(ITableEntryHandle entry, MouseEventArgs e);

        void PostprocessMouseEnter(ITableEntryHandle entry, MouseEventArgs e);

        void PreprocessMouseLeave(ITableEntryHandle entry, MouseEventArgs e);

        void PostprocessMouseLeave(ITableEntryHandle entry, MouseEventArgs e);

        void PreprocessMouseMove(ITableEntryHandle entry, MouseEventArgs e);

        void PostprocessMouseMove(ITableEntryHandle entry, MouseEventArgs e);

        void PreprocessMouseWheel(ITableEntryHandle entry, MouseWheelEventArgs e);

        void PostprocessMouseWheel(ITableEntryHandle entry, MouseWheelEventArgs e);

        void PreprocessNavigate(ITableEntryHandle entry, TableEntryNavigateEventArgs e);

        void PostprocessNavigate(ITableEntryHandle entry, TableEntryNavigateEventArgs e);

        void PreprocessNavigateToHelp(ITableEntryHandle entry, TableEntryEventArgs e);

        void PostprocessNavigateToHelp(ITableEntryHandle entry, TableEntryEventArgs e);

        void PreprocessQueryContinueDrag(ITableEntryHandle entry, QueryContinueDragEventArgs e);

        void PostprocessQueryContinueDrag(ITableEntryHandle entry, QueryContinueDragEventArgs e);
    }
}
