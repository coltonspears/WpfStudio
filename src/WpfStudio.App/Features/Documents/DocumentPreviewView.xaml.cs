using System.Windows;
using System.Windows.Controls;
using WpfStudio.App.Controls;

namespace WpfStudio.App.Features.Documents;

/// <summary>The rendered side of a document with a <see cref="DocumentPreviewViewModel"/>: the page or the table, and a bar with what there is to say about it.</summary>
public partial class DocumentPreviewView : UserControl
{
    /// <summary>The editor beside it, which a page scrolls along with.</summary>
    public static readonly DependencyProperty EditorProperty = DependencyProperty.Register(nameof(Editor), typeof(EditorSurface), typeof(DocumentPreviewView));
    public DocumentPreviewView() => InitializeComponent();

    public EditorSurface? Editor
    {
        get => (EditorSurface?)GetValue(EditorProperty);
        set => SetValue(EditorProperty, value);
    }
}
