using System.ComponentModel.Composition;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Imaging;
using Microsoft.VisualStudio.Imaging.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Adornments;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using WpfStudio.Extensions.Host.Editing.Parts;

namespace WpfStudio.Extensions.Host.Editing.ToolTips;

/// <summary>
/// Turns what extensions describe, such as a line of colored text with a picture before it, into elements of WPF.
/// </summary>
[Export(typeof(IViewElementFactoryService))]
[Export]
internal sealed class ElementViews : IViewElementFactoryService
{
    private const double PictureSide = 16;

    /// <summary>
    /// The extensions that draw descriptions of their own.
    /// </summary>
    [ImportMany]
    public required IEnumerable<Lazy<IViewElementFactory, PartInfo>> Factories { get; init; }

    /// <summary>
    /// The looks of text.
    /// </summary>
    [Import]
    public required IClassificationFormatMapService Looks { get; init; }

    /// <summary>
    /// The kinds of text.
    /// </summary>
    [Import]
    public required IClassificationTypeRegistryService Types { get; init; }

    /// <summary>
    /// Keeps failures of extensions with them.
    /// </summary>
    [Import]
    public required IGuardedOperations Guard { get; init; }

    /// <inheritdoc/>
    public TView? CreateViewElement<TView>(ITextView textView, object? model)
        where TView : class
    {
        if (model is null or TView)
        {
            return model as TView;
        }

        // One made for exactly this kind of description goes before one for its base class.
        for (var type = model.GetType(); type is not null; type = type.BaseType)
        {
            var name = type.AssemblyQualifiedName;
            foreach (var factory in Orderer.Order(Factories).Where(factory => factory.Metadata.From == name))
            {
                if (Guard.InstantiateExtension(this, factory) is { } maker && Guard.CallExtensionPoint(maker, () => maker.CreateViewElement<TView>(textView, model), null) is { } made)
                {
                    return made;
                }
            }
        }

        return Draw(textView, model) as TView;
    }

    private UIElement? Draw(ITextView view, object model) => model switch
    {
        ContainerElement container  => DrawContainer(view, container),
        ClassifiedTextElement text  => new ClassifiedText(text, Looks.GetClassificationFormatMap(view), Types),
        ImageElement image          => DrawImage(image),
        ITextBuffer buffer          => DrawText(buffer.CurrentSnapshot.GetText()),
        _                           => DrawText(model.ToString() ?? "")
    };

    private Panel DrawContainer(ITextView view, ContainerElement container)
    {
        var isStacked = container.Style.HasFlag(ContainerElementStyle.Stacked);
        Panel panel = isStacked ? new StackPanel() : new WrapPanel();
        foreach (var element in container.Elements)
        {
            if (CreateViewElement<UIElement>(view, element) is not { } drawn)
            {
                continue;
            }

            if (drawn is FrameworkElement { Parent: null } own && container.Style.HasFlag(ContainerElementStyle.VerticalPadding))
            {
                own.Margin = new Thickness(0, 4, 0, 4);
            }

            panel.Children.Add(drawn);
        }

        return panel;
    }

    private static CrispImage DrawImage(ImageElement image) => new()
    {
        Moniker = new ImageMoniker { Guid = image.ImageId.Guid, Id = image.ImageId.Id },
        Width = PictureSide,
        Height = PictureSide,
        Margin = new Thickness(0, 0, 4, 0),
        VerticalAlignment = VerticalAlignment.Center
    };

    private static TextBlock DrawText(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };
}
