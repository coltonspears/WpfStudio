using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Git.RebasePlan;

namespace WpfStudio.App.Features.RebasePlan;

/// <summary>An entry of a row's action dropdown. Squash and fix-up are disabled, with the reason, on the first kept commit.</summary>
public sealed partial class RebasePlanActionChoice(RebasePlanAction action, string label, string note) : ObservableObject
{
    public RebasePlanAction Action => action;
    public string Label => label;
    /// <summary>What the action does, shown beside its name in the open list.</summary>
    public string Note => note;
    [ObservableProperty] public partial bool IsEnabled { get; set; } = true;
    /// <summary>Why the entry is disabled; shown as its tooltip.</summary>
    [ObservableProperty] public partial string? Reason { get; set; }
    public override string ToString() => label;
}

/// <summary>One commit of the plan: what happens to it, and the message editor for the commit it starts when that message is the user's to write.</summary>
public sealed partial class RebasePlanRowViewModel : ObservableObject
{
    private readonly Action _changed;
    private bool _quiet;

    public RebasePlanRowViewModel(RebasePlanCommit commit, RebasePlanAction action, Action changed)
    {
        Commit = commit;
        _changed = changed;
        Actions =
        [
            new(RebasePlanAction.Pick, "Pick", "Keep the commit as it is"),
            new(RebasePlanAction.Reword, "Reword", "Keep its changes and write a new message"),
            new(RebasePlanAction.Squash, "Squash", "Join it to the previous one, with both messages"),
            new(RebasePlanAction.Fixup, "Fixup", "Join it to the previous one, without its message"),
            new(RebasePlanAction.Drop, "Drop", "Leave the commit out")
        ];
        _quiet = true;
        Action = action;
        _quiet = false;
    }

    public RebasePlanCommit Commit { get; }
    public IReadOnlyList<RebasePlanActionChoice> Actions { get; }
    public string PushedText => Commit.IsPushed ? "pushed: rewriting it needs a force push" : "";
    public string Details => $"{Commit.Author} · {Commit.RelativeDate}" + (Commit.IsOnTarget ? " · already on the target" : "");

    [ObservableProperty] public partial RebasePlanAction Action { get; set; }
    /// <summary>The message of the commit this row starts, shown when it is a reword or others are squashed into it.</summary>
    [ObservableProperty] public partial string Message { get; set; } = "";
    [ObservableProperty] public partial bool ShowsMessage { get; private set; }
    [ObservableProperty] public partial string MessageLabel { get; private set; } = "";
    [ObservableProperty] public partial string? MessageProblem { get; private set; }
    [ObservableProperty] public partial bool CanMoveUp { get; private set; }
    [ObservableProperty] public partial bool CanMoveDown { get; private set; }

    /// <summary>The user typed the message; it is no longer refilled as the plan changes.</summary>
    public bool MessageEdited { get; private set; }

    public bool IsDropped => Action == RebasePlanAction.Drop;

    partial void OnActionChanged(RebasePlanAction value)
    {
        OnPropertyChanged(nameof(IsDropped));
        if (!_quiet) _changed();
    }

    partial void OnMessageChanged(string value)
    {
        if (_quiet) return;
        MessageEdited = true;
        _changed();
    }

    /// <summary>Updates what the plan decides for this row, without counting it as the user's change.</summary>
    internal void Apply(bool showsMessage, string label, string defaultMessage, string? joinProblem, bool canMoveUp, bool canMoveDown)
    {
        _quiet = true;
        try
        {
            ShowsMessage = showsMessage;
            MessageLabel = label;
            if (showsMessage && !MessageEdited) Message = defaultMessage;
            MessageProblem = showsMessage && string.IsNullOrWhiteSpace(Message) ? "Write a message: an empty one is refused." : null;
            foreach (var choice in Actions.Where(choice => choice.Action is RebasePlanAction.Squash or RebasePlanAction.Fixup))
            {
                choice.IsEnabled = joinProblem is null;
                choice.Reason = joinProblem;
            }
            CanMoveUp = canMoveUp;
            CanMoveDown = canMoveDown;
        }
        finally { _quiet = false; }
    }

    /// <summary>Back to Pick with Git's message, as when the form opened.</summary>
    internal void Reset(RebasePlanAction action)
    {
        _quiet = true;
        try { Action = action; MessageEdited = false; Message = ""; }
        finally { _quiet = false; }
    }

    /// <summary>Sets the action as autosquash decides it, without recomputing the plan for each row.</summary>
    internal void SetActionQuietly(RebasePlanAction action)
    {
        _quiet = true;
        try { Action = action; }
        finally { _quiet = false; }
    }
}
