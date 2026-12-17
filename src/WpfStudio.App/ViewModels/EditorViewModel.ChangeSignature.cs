using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.App.ViewModels;

/// <summary>The C# refactorings the editor's Refactor menu offers beside rename: change signature and the member refactorings.</summary>
public sealed partial class EditorViewModel
{
    /// <summary>Asks the shell for a refactoring by its kind (<c>ChangeSignature</c> or a <see cref="WpfStudio.Contracts.MemberRefactoringKinds"/> name).</summary>
    public event Action<string>? MemberRefactoringRequested;

    [RelayCommand]
    private void MemberRefactoring(string? kind)
    {
        if (kind is not null && IsCSharp) MemberRefactoringRequested?.Invoke(kind);
    }
}
