using System.ComponentModel;
using System.Globalization;
using System.Windows.Markup;

namespace Microsoft.VisualStudio.Extensibility.UI;

/// <summary>
/// Makes what a fragment describes as soon as a window is bound to it.
/// </summary>
internal sealed class XamlFragmentConverter : TypeConverter
{
    /// <inheritdoc/>
    public override bool CanConvertTo(ITypeDescriptorContext context, Type destinationType) => true;

    /// <inheritdoc/>
    public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType) =>
        value is XamlFragment fragment ? XamlReader.Parse(fragment.Xaml) : base.ConvertTo(context, culture, value, destinationType);
}
