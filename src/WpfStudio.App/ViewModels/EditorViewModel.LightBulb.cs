using CommunityToolkit.Mvvm.Input;
using WpfStudio.Contracts;

namespace WpfStudio.App.ViewModels;

/// <summary>What the light bulb beside the caret line shows: nothing, a refactoring, or a fix.</summary>
public enum LightBulbKind { None, Refactoring, Fix }

public sealed partial class EditorViewModel
{
    /// <summary>
    /// How long the light bulb lets the worker look for quick actions at a resting caret. It runs at every pause, so it is short;
    /// Ctrl+. itself takes longer and may find more.
    /// </summary>
    public static int LightBulbBudgetMilliseconds { get; set; } = 400;

    /// <summary>The shell opens the member choice form for an offer chosen in the quick actions menu, at the caret it was offered for.</summary>
    public Func<EditorViewModel, MemberRefactoringsResult, MemberRefactoringOffer, int, Task>? MemberRefactoringApplier { get; set; }
    private readonly Dictionary<string, (MemberRefactoringOffer Offer, MemberRefactoringsResult Result, int Position)> _memberOffers = new(StringComparer.Ordinal);

    /// <summary>
    /// Lists the member refactorings at <paramref name="position"/>, or none when the worker cannot. A failure here must not hide
    /// the quick actions listed beside them, so it is reported and swallowed.
    /// </summary>
    private async Task<(MemberRefactoringsResult? Result, int Position)> FetchMemberRefactoringsAsync(int position, long version, CancellationToken token)
    {
        try
        {
            return (await _workspace.GetMemberRefactoringsAsync(new(State.Path, position, version), token), position);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _report("Member refactorings: " + ex.Message);
            return (null, position);
        }
    }

    /// <summary>Puts the member refactorings into the quick actions, after the fixes and before Roslyn's own refactorings.</summary>
    private void ShowMemberRefactorings((MemberRefactoringsResult? Result, int Position) members)
    {
        _memberOffers.Clear();
        if (members.Result is not { } result || result.Version != State.Version) return;
        var index = CodeActions.TakeWhile(item => item.IsFix).Count();
        foreach (var offer in result.Offers)
        {
            var entry = new CodeActionEntry("member:" + offer.Kind, offer.Title, "Refactor");
            _memberOffers[entry.Id] = (offer, result, members.Position);
            CodeActions.Insert(index++, new(entry, ApplyMemberRefactoringCommand));
        }
    }

    [RelayCommand]
    private async Task ApplyMemberRefactoringAsync(CodeActionEntry? action)
    {
        if (action is null || _disposed || IsReadOnly || !_workspace.IsConnected || !_memberOffers.TryGetValue(action.Id, out var chosen)
            || chosen.Result.Version != State.Version || !CodeActions.Any(item => ReferenceEquals(item.Action, action)))
        {
            ClearQuickFixes();
            LanguageStatus = "The document changed. Press Ctrl+. again.";
            return;
        }
        try
        {
            if (MemberRefactoringApplier is { } apply) await apply(this, chosen.Result, chosen.Offer, chosen.Position);
        }
        catch (Exception ex)
        {
            LanguageStatus = ex.Message;
            _report(ex.Message);
        }
        finally
        {
            ClearQuickFixes();
            _memberOffers.Clear();
        }
    }

    /// <summary>
    /// Whether Ctrl+. would offer something at <paramref name="offset"/>, for the light bulb: a member refactoring, or another action
    /// the worker finds within <see cref="LightBulbBudgetMilliseconds"/>. None when the answer is stale or the worker cannot say.
    /// </summary>
    public async Task<LightBulbKind> ProbeQuickActionsAsync(int offset, CancellationToken token)
    {
        if (!IsCSharp || IsReadOnly || _disposed || !_workspace.IsConnected) return LightBulbKind.None;
        await SyncAsync(token);
        long version = State.Version;
        var result = await _workspace.GetMemberRefactoringsAsync(new(State.Path, Math.Clamp(offset, 0, State.Content.Length), version, LightBulbBudgetMilliseconds), token);
        if (_disposed || result.Version != version || State.Version != version) return LightBulbKind.None;
        return result.HasFixes ? LightBulbKind.Fix : result.HasQuickActions ? LightBulbKind.Refactoring : LightBulbKind.None;
    }
}
