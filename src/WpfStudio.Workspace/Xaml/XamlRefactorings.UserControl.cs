using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Xaml;

/// <summary>Extract to UserControl.</summary>
internal static partial class XamlRefactorings
{
    private static XamlRefactoringOffer? OfferExtractUserControl(Document document) => null;

    private static XamlRefactoringResult ApplyExtractUserControl(Document document, XamlRefactoringChoices choices) => throw NotHere();
}
