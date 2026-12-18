using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeRefactorings;

namespace WpfStudio.Workspace.WpfRefactorings;

/// <summary>
/// The WPF refactorings offered under Ctrl+. next to Roslyn's own: dependency properties, notifying properties and
/// INotifyPropertyChanged. <see cref="CodeActionCatalog"/> runs every provider each time actions are asked for, so each of
/// these decides from syntax alone that it has nothing to offer before it asks for a semantic model.
/// </summary>
public static class WpfRefactoringCatalog
{
    public static IEnumerable<CodeRefactoringProvider> Create() =>
        [new WpfRefactoringDependencyProperty(), new WpfRefactoringNotifyingProperty(), new WpfRefactoringImplementNotify(),
         new WpfRefactoringWrapper(), new WpfRefactoringObservableProperty()];

    /// <summary>Raised with the document's id each time one of these providers asks for a semantic model, so tests can see that a caret elsewhere costs nothing.</summary>
    internal static event Action<DocumentId>? SemanticModelRequested;

    internal static Task<SemanticModel?> SemanticModelAsync(Document document, CancellationToken cancellationToken)
    {
        SemanticModelRequested?.Invoke(document.Id);
        return document.GetSemanticModelAsync(cancellationToken);
    }
}
