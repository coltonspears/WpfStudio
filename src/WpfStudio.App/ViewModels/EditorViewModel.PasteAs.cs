using WpfStudio.Core.Text.PasteAs;

namespace WpfStudio.App.ViewModels;

/// <summary>Which Edit › Paste as conversions suit this file, for the menu to enable only those.</summary>
public sealed partial class EditorViewModel
{
    private PasteAsLanguage PasteAsLanguage => PasteAsConversion.LanguageOf(State.Path);
    /// <summary>The three C# strings, and JSON and XML as C# classes.</summary>
    public bool OffersPasteAsCSharp => !IsReadOnly && PasteAsConversion.IsOffered(PasteAsKind.CSharpString, PasteAsLanguage);
    public bool OffersPasteAsXml => !IsReadOnly && PasteAsConversion.IsOffered(PasteAsKind.XmlEscaped, PasteAsLanguage);
    public bool OffersPasteAsComment => !IsReadOnly && PasteAsConversion.IsOffered(PasteAsKind.Comment, PasteAsLanguage);
    public bool OffersPasteAsPath => !IsReadOnly && PasteAsConversion.IsOffered(PasteAsKind.Path, PasteAsLanguage);
}
