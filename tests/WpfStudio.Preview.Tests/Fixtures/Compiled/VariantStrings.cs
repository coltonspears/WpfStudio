using System.Globalization;
using System.Resources;

namespace WpfStudio.PreviewFixture;

/// <summary>A string with a German translation, read as a generated resource class reads it: in the UI culture of the thread that asks.</summary>
public static class VariantStrings
{
    private static readonly ResourceManager Manager = new("WpfStudio.PreviewFixture.VariantStrings", typeof(VariantStrings).Assembly);

    public static string Greeting => Manager.GetString(nameof(Greeting), CultureInfo.CurrentUICulture) ?? "";
}
