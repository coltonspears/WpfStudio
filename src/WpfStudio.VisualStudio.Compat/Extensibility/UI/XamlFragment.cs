using System.ComponentModel;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// Something of WPF, written as XAML so that an extension needn't make it itself.
/// </summary>
[TypeConverter(typeof(XamlFragmentConverter))]
public sealed class XamlFragment
{
    public XamlFragment(string xaml)
    {
        Xaml = xaml;
    }

    public XamlFragment(object xamlSerializable)
        : this(System.Windows.Markup.XamlWriter.Save(xamlSerializable))
    {
    }

    public string Xaml { get; }
}
