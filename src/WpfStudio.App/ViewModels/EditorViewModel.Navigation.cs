using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Contracts;
using WpfStudio.Core.Threading;
using WpfStudio.Workspace;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.App.ViewModels;

/// <summary>
/// An entry of a navigation bar list: a type, a member, or an element of XAML. <paramref name="Target"/> is the
/// <see cref="NavigationType"/>, <see cref="NavigationMember"/> or <see cref="XamlPathElement"/> it goes to; a separator has none.
/// </summary>
public sealed record NavigationChoice(string Text, string Glyph, string? Detail = null, int Indent = 0, bool IsDimmed = false, object? Target = null, bool IsCurrent = false)
{
    public bool IsSeparator => Target is null;
    public static NavigationChoice Separator(string text) => new(text, "");
}

/// <summary>
/// The navigation bar above the editor: the types of a C# file and the members of the one the caret is in, or the caret's element
/// path in XAML. It follows the caret only while a bar shows it, after the caret rests, and asks the language worker for a C# file's
/// declarations only once its text has changed and typing has paused; caret moves in between reuse them.
/// </summary>
public sealed partial class EditorViewModel
{
    private static readonly TimeSpan CaretPause = TimeSpan.FromMilliseconds(120), TypingPause = TimeSpan.FromMilliseconds(450);
    private SerialDebouncedWork? _navigationWork;
    private int _navigationViews;
    private IReadOnlyList<OutlineEntry> _outline = [];
    private long _outlineVersion = -1;
    private readonly Lock _pathGate = new();
    private XamlElementPathTracker? _pathTracker;
    // Members other files declare, for one type of one version of the text; asked for when the member list opens.
    private (long Version, (string? Namespace, string Name) Type, IReadOnlyList<NavigationMember> Members)? _elsewhere;

    /// <summary>Lists members by name rather than by position, in every editor, until switched back.</summary>
    private static bool s_membersByName;

    public bool HasNavigationBar => IsCSharp || IsXaml;
    [ObservableProperty] public partial IReadOnlyList<NavigationType> NavigationTypes { get; private set; } = [];
    [ObservableProperty] public partial NavigationType? NavigationTypeAtCaret { get; private set; }
    [ObservableProperty] public partial NavigationMember? NavigationMemberAtCaret { get; private set; }
    [ObservableProperty] public partial XamlElementPath ElementPath { get; private set; } = XamlElementPath.Empty;
    public bool MembersByName { get => s_membersByName; set { if (s_membersByName == value) return; s_membersByName = value; OnPropertyChanged(); } }

    /// <summary>Asks the bar to open the member list, or in XAML the list of the innermost element's children, with its filter focused.</summary>
    public event Action? MemberListRequested;
    /// <summary>False when no bar is shown to open it.</summary>
    public bool RequestMemberList()
    {
        if (!HasNavigationBar || _navigationViews == 0 || MemberListRequested is null) return false;
        MemberListRequested.Invoke();
        return true;
    }
    /// <summary>A navigation bar entry was chosen that leads to a line of a file, this one or another; the shell goes there and remembers where the caret was.</summary>
    public event Action<string, int, int>? NavigationChosen;

    /// <summary>A bar showing this editor was loaded. The bar follows the caret only while at least one is.</summary>
    public void AttachNavigation()
    {
        if (!HasNavigationBar || _disposed || _navigationViews++ > 0) return;
        State.PropertyChanged += NavigationStateChanged;
        ScheduleNavigation(TimeSpan.Zero);
    }

    public void DetachNavigation()
    {
        if (_navigationViews == 0 || --_navigationViews > 0) return;
        State.PropertyChanged -= NavigationStateChanged;
        _navigationWork?.Cancel();
    }

    private void NavigationStateChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Core.Documents.DocumentState.Content)) ScheduleNavigation(TypingPause);
        else if (args.PropertyName == nameof(Core.Documents.DocumentState.CaretOffset))
            ScheduleNavigation(IsXaml || _outlineVersion == State.Version ? CaretPause : TypingPause);
    }

    /// <summary>Asks for the types of a file that was drawn before there was a worker to list them, as one reopened with its solution is.</summary>
    private void CatchUpNavigation()
    {
        if (IsCSharp && _navigationViews > 0 && _outlineVersion != State.Version && _workspace.IsConnected) ScheduleNavigation(TimeSpan.Zero);
    }

    private void ScheduleNavigation(TimeSpan delay)
    {
        if (_disposed) return;
        (_navigationWork ??= new(_lifetime.Token)).RunAsync(delay, UpdateNavigationAsync).Forget(ReportFault);
    }

    // Runs on the thread pool: the debouncer does not come back to the UI thread, so the model is read and written through the dispatcher.
    private async Task UpdateNavigationAsync(CancellationToken token)
    {
        string text = "";
        long version = 0;
        int caret = 0;
        bool needOutline = false;
        await _dispatcher.InvokeAsync(() => { text = State.Content; version = State.Version; caret = State.CaretOffset; needOutline = _outlineVersion != version; }, token);
        if (IsXaml)
        {
            XamlElementPath path;
            lock (_pathGate) path = (_pathTracker ??= new()).At(text, caret, token);
            await _dispatcher.InvokeAsync(() => { if (!token.IsCancellationRequested && !_disposed) ElementPath = path; }, token);
            return;
        }
        IReadOnlyList<OutlineEntry>? outline = null;
        if (needOutline)
        {
            if (!_workspace.IsConnected) return;
            try { outline = await _workspace.GetOutlineAsync(new(State.Path, text), token); }
            catch (Exception) when (!token.IsCancellationRequested) { return; } // The bar keeps what it showed; the next pause asks again.
        }
        await _dispatcher.InvokeAsync(() =>
        {
            if (token.IsCancellationRequested || _disposed || version != State.Version) return;
            if (outline is not null) { (_outline, _outlineVersion) = (outline, version); NavigationTypes = NavigationBar.Types(outline); }
            var type = NavigationBar.TypeAt(NavigationTypes, State.CaretOffset);
            NavigationTypeAtCaret = type;
            NavigationMemberAtCaret = NavigationBar.MemberAt(NavigationBar.Members(_outline, type), State.CaretOffset);
        }, token);
    }

    /// <summary>The type list: every type of the file, nested ones indented under theirs.</summary>
    public IReadOnlyList<NavigationChoice> TypeChoices() =>
        NavigationTypes.Select(type => new NavigationChoice(type.Name, GlyphFor(type.Kind), type.IsTopLevel ? null : type.Kind.ToLowerInvariant(), type.Depth, Target: type,
            IsCurrent: ReferenceEquals(type, NavigationTypeAtCaret))).ToArray();

    /// <summary>
    /// The member list of the type the caret is in: its members in this file, then, dimmed after a separator, those other parts of it
    /// and its base types declare elsewhere. Those come from the language worker, once for each version of the text.
    /// </summary>
    public async Task<IReadOnlyList<NavigationChoice>> MemberChoicesAsync(CancellationToken token)
    {
        var type = NavigationTypeAtCaret;
        if (type is null) return [];
        var choices = OwnMemberChoices().ToList();
        if (!IsCSharp || type.IsTopLevel || type.Kind is "Enum" or "Delegate" || !_workspace.IsConnected || IsReadOnly) return choices;
        IReadOnlyList<NavigationMember> elsewhere;
        long version = State.Version;
        if (_elsewhere is { } cached && cached.Version == version && cached.Type == (type.Namespace, type.FullName)) elsewhere = cached.Members;
        else
        {
            try
            {
                await SyncAsync(token);
                if (version != State.Version) return choices;
                var result = await _workspace.GetTypeMembersAsync(new(State.Path, type.Start, version), token);
                elsewhere = result.Members.Select(member => new NavigationMember(member.Name, member.Kind, member.Type, member.Location.Start, member.Location.Start,
                    member.Location.Line, member.Location.Column, member.Location.Path, member.Inherited ? "from " + member.Origin : "in " + member.Origin)).ToArray();
                _elsewhere = (version, (type.Namespace, type.FullName), elsewhere);
            }
            catch (Exception) when (!token.IsCancellationRequested) { return choices; } // This file's own members still help.
        }
        if (elsewhere.Count == 0) return choices;
        choices.Add(NavigationChoice.Separator("Declared elsewhere"));
        choices.AddRange(NavigationBar.Order(elsewhere, MembersByName).Select(member => MemberChoice(member)));
        return choices;
    }

    /// <summary>The members of the caret's type that this file declares, at once and without asking the worker.</summary>
    public IReadOnlyList<NavigationChoice> OwnMemberChoices() =>
        NavigationTypeAtCaret is { } type ? NavigationBar.Members(_outline, type, MembersByName).Select(member => MemberChoice(member)).ToArray() : [];

    private NavigationChoice MemberChoice(NavigationMember member) =>
        new(member.Name, GlyphFor(member.Kind), member.IsElsewhere ? member.Origin : member.Type, IsDimmed: member.IsElsewhere, Target: member,
            IsCurrent: !member.IsElsewhere && member.Start == NavigationMemberAtCaret?.Start && member.Name == NavigationMemberAtCaret?.Name);

    /// <summary>The elements directly inside one on the caret's path.</summary>
    public static IReadOnlyList<NavigationChoice> ChildChoices(XamlPathSegment segment) =>
        segment.Children.Select(child => new NavigationChoice(child.Display, "Markup", Target: child)).ToArray();

    /// <summary>Goes where a chosen entry leads: a type or member to its name, an element to its start tag, which is selected.</summary>
    public void Choose(NavigationChoice choice)
    {
        switch (choice.Target)
        {
            case NavigationType type: NavigationChosen?.Invoke(State.Path, type.Line, type.Column); break;
            case NavigationMember member: NavigationChosen?.Invoke(member.Path ?? State.Path, member.Line, member.Column); break;
            case XamlPathElement element: SelectElement(element); break;
        }
    }

    // The caret's line is reported by the editor on screen; the offset is there at once after a jump.
    private int LineOfCaret => State.Content.AsSpan(0, Math.Min(State.CaretOffset, State.Content.Length)).Count('\n') + 1;

    /// <summary>Puts the caret on the first line of the next or previous block that differs from the last commit. False when there is none.</summary>
    public bool GoToChange(bool forward)
    {
        var line = LineOfCaret;
        var target = forward ? LineChanges.FirstOrDefault(change => change.StartLine > line) : LineChanges.LastOrDefault(change => change.StartLine < line);
        if (target is null) return false;
        var lines = State.Content.AsSpan().Count('\n') + 1;
        // Lines deleted at the end of the file are marked after its last one.
        if (Math.Min(target.StartLine, lines) == line) return false;
        NavigationChosen?.Invoke(State.Path, Math.Min(target.StartLine, lines), 1);
        return true;
    }

    /// <summary>Puts the caret on the name of the next or previous type, member or named element. False when there is none.</summary>
    public async Task<bool> GoToMemberAsync(bool forward)
    {
        if (await OutlineAsync() is not { } outline) return false;
        var line = LineOfCaret;
        var target = forward ? outline.Where(entry => entry.Line > line).MinBy(entry => entry.Line) : outline.Where(entry => entry.Line < line).MaxBy(entry => entry.Line);
        if (target is null) return false;
        NavigationChosen?.Invoke(State.Path, target.Line, target.Column);
        return true;
    }

    /// <summary>Selects an element's start tag, when the text still has one there.</summary>
    public void SelectElement(XamlPathElement element)
    {
        int start = Math.Clamp(element.Start, 0, State.Content.Length), end = Math.Clamp(element.StartTagEnd, start, State.Content.Length);
        if (start >= State.Content.Length || State.Content[start] != '<') { Navigate(start); return; }
        RestoreSelection(start, start, end - start);
    }

    // ------------------------------------------------------------------ Peek definition
    /// <summary>The Peek Definition card open under the caret's line, or null. Editing the text under it closes it.</summary>
    [ObservableProperty] public partial PeekViewModel? Peek { get; set; }
    partial void OnPeekChanged(PeekViewModel? oldValue, PeekViewModel? newValue)
    {
        if (oldValue is not null) { oldValue.Closed -= ClosePeek; State.ContentChanged -= ClosePeekForEdit; }
        if (newValue is not null) { newValue.Closed += ClosePeek; State.ContentChanged += ClosePeekForEdit; }
    }
    private void ClosePeek() => Peek = null;
    // The card shows the text as it was; an edit under it would leave it pointing at the wrong line.
    private void ClosePeekForEdit(object? sender, EventArgs args) => Peek = null;

    // ------------------------------------------------------------------ Tab state
    /// <summary>A pinned tab sits before the others, shows a pin, and stays when tabs are closed in bulk.</summary>
    [ObservableProperty] public partial bool IsPinned { get; set; }
    [ObservableProperty] public partial bool IsPreview { get; set; }
    partial void OnIsPinnedChanged(bool value) => IsPreview &= !value;
    /// <summary>How far the editor showing this document was last scrolled, as its view reports it; kept for "Reopen closed tab".</summary>
    public double ScrollOffset { get; set; }
    /// <summary>A scroll position for the next view that shows this document to restore, once; set when a closed tab is reopened.</summary>
    public double? PendingScroll { get; set; }

    /// <summary>The glyph for a kind of declaration, as the outline, the worker and XAML name kinds.</summary>
    internal static string GlyphFor(string kind) => kind switch
    {
        "Class" or "Record" => "SymbolClass", "Struct" => "SymbolStruct", "Interface" => "SymbolInterface", "Enum" => "SymbolEnum",
        "Delegate" => "SymbolDelegate", "Enum member" => "SymbolEnumMember", "Method" or "Constructor" => "SymbolMethod", "Property" => "SymbolProperty",
        "Field" => "SymbolField", "Constant" => "SymbolConstant", "Event" => "SymbolEvent", NavigationBar.TopLevelKind => "Braces", _ => "SymbolOther"
    };
}
