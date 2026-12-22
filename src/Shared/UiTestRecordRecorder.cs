using WpfStudio.Inspection.Protocol;

namespace WpfStudio.Inspection.UiTestRecord;

/// <summary>
/// What the agent read from an element to choose its locator. <paramref name="ControlType"/> is the UI Automation control type's name.
/// <paramref name="IsFromTemplate"/> says a template made the element, so every copy of it shares its AutomationId and x:Name.
/// </summary>
internal sealed record UiTestRecordElementFacts(string ControlType, string? AutomationId = null, string? XName = null, string? AutomationName = null,
    string? VisibleText = null, bool IsFromTemplate = false);

/// <summary>
/// Chooses how a test finds an element, in this order: AutomationProperties.AutomationId, x:Name (WPF reports it as the AutomationId when
/// none is set), AutomationProperties.Name with the control type, the visible text with the control type, and last a path of control
/// types and indexes from the window. The first two are strong; the rest can match another element or stop matching when text
/// changes, and a template's names are shared by every copy of it, so those are weak too.
/// </summary>
internal static class UiTestRecordLocatorChooser
{
    /// <summary>Visible text longer than this, or on several lines, is no good for finding an element.</summary>
    public const int MaximumTextLocator = 100;

    /// <param name="path">Read only when nothing better finds the element: walking the tree costs more than reading properties.</param>
    public static UiTestRecordLocator Choose(UiTestRecordElementFacts facts, Func<IReadOnlyList<UiTestRecordPathPart>?> path)
    {
        string? templateNote = facts.IsFromTemplate ? "A template made this element, so its other copies have the same name." : null;
        if (Usable(facts.AutomationId) is { } id)
            return new(UiTestRecordLocatorKinds.AutomationId, templateNote is null ? UiTestRecordStrengths.Strong : UiTestRecordStrengths.Weak, id, facts.ControlType, Note: templateNote);
        if (Usable(facts.XName) is { } name)
            return new(UiTestRecordLocatorKinds.Name, templateNote is null ? UiTestRecordStrengths.Strong : UiTestRecordStrengths.Weak, name, facts.ControlType, Note: templateNote);
        if (Usable(facts.AutomationName) is { } automationName)
            return new(UiTestRecordLocatorKinds.AutomationName, UiTestRecordStrengths.Weak, automationName, facts.ControlType,
                Note: "AutomationProperties.Name is often translated or reworded.");
        if (Usable(facts.VisibleText) is { Length: <= MaximumTextLocator } text && text.IndexOfAny(['\r', '\n']) < 0)
            return new(UiTestRecordLocatorKinds.Text, UiTestRecordStrengths.Weak, text, facts.ControlType,
                Note: "Visible text changes with the data, the language and the wording.");
        if (path() is { Count: > 0 } parts)
            return new(UiTestRecordLocatorKinds.Path, UiTestRecordStrengths.Weak, null, facts.ControlType, [.. parts.Take(UiTestRecordProtocol.MaximumPathLength)],
                "A path of positions breaks when the window's layout changes.");
        return new(UiTestRecordLocatorKinds.None, UiTestRecordStrengths.Weak, null, facts.ControlType, Note: "Nothing identifies this element. Give it an AutomationId.");
    }

    /// <summary>A name or text worth matching: trimmed, not empty, cut to the protocol's label length.</summary>
    public static string? Usable(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        return value.Length <= UiTestRecordProtocol.MaximumLabelLength ? value : value[..UiTestRecordProtocol.MaximumLabelLength];
    }

    /// <summary>
    /// The text as WPF shows it and UI Automation reports it as the name: the first single underscore marks the access key and is
    /// dropped, and a doubled one is a literal underscore. "_Save" is "Save"; "Save__as" is "Save_as".
    /// </summary>
    public static string WithoutAccessKey(string text)
    {
        if (text.IndexOf('_') < 0) return text;
        var builder = new System.Text.StringBuilder(text.Length);
        bool keyFound = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '_' && i + 1 < text.Length)
            {
                if (text[i + 1] == '_')
                {
                    builder.Append('_');
                    i++;
                    continue;
                }
                if (!keyFound)
                {
                    keyFound = true;
                    continue;
                }
            }
            builder.Append(text[i]);
        }
        return builder.ToString();
    }
}

/// <summary>
/// The steps of one recording, in the order they began, with keystrokes coalesced. Typing into a field makes one pending step, placed where
/// the first keystroke came; further keystrokes into the same field add nothing. It is completed, with the field's whole text, when the
/// field loses focus or another step starts: the methods that can end typing return the fields whose text the caller must now read, on
/// the field's own thread, and pass to <see cref="Complete"/>. A password field's step is completed without reading anything.
/// Steps are published in order, and a pending one holds back those after it until it is complete. Thread-safe.
/// </summary>
internal sealed class UiTestRecordStepBuffer(int maximumSteps)
{
    private enum State { Typing, Waiting, Done }

    private sealed class Entry(UiTestRecordStep step, object? field, State state)
    {
        public UiTestRecordStep Step = step;
        public readonly object? Field = field;
        public State State = state;
    }

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];
    private readonly int _maximum = Math.Clamp(maximumSteps, 1, UiTestRecordProtocol.MaximumSteps);
    private int _published;
    private long _sequence;

    public int Maximum => _maximum;

    public int Count
    {
        get
        {
            lock (_gate) return _entries.Count;
        }
    }

    /// <summary>A step was dropped because the recording already holds <see cref="Maximum"/> steps.</summary>
    public bool CapReached { get; private set; }

    /// <summary>A keystroke changed <paramref name="field"/>. Starts its pending step unless the field is already the one being typed into.</summary>
    /// <param name="step">The step to keep: its kind (type or secret), target and window. Its sequence and value are filled in here.</param>
    /// <returns>Other fields whose typing has now ended.</returns>
    public IReadOnlyList<object> Typed(object field, UiTestRecordStep step)
    {
        lock (_gate)
        {
            if (_entries.Count > 0 && _entries[^1] is { State: State.Typing } last && ReferenceEquals(last.Field, field)) return [];
            var ended = EndTyping(except: null);
            Append(step, field, State.Typing);
            return ended;
        }
    }

    /// <summary>A step that is complete when it happens: a click, a selection, a toggle, a key or a window.</summary>
    /// <returns>Fields whose typing has now ended.</returns>
    public IReadOnlyList<object> Add(UiTestRecordStep step)
    {
        lock (_gate)
        {
            var ended = EndTyping(except: null);
            Append(step, null, State.Done);
            return ended;
        }
    }

    /// <summary><paramref name="field"/> lost the keyboard focus.</summary>
    /// <returns>The field itself when it was being typed into.</returns>
    public IReadOnlyList<object> FocusLeft(object field)
    {
        lock (_gate)
        {
            var ended = new List<object>();
            foreach (var entry in _entries.Skip(_published))
                if (entry.State == State.Typing && ReferenceEquals(entry.Field, field)) End(entry, ended);
            return ended;
        }
    }

    /// <summary>Every field still being typed into or waiting for its text, for stopping the recording.</summary>
    public IReadOnlyList<object> EndAll()
    {
        lock (_gate)
        {
            var waiting = new List<object>();
            foreach (var entry in _entries.Skip(_published))
            {
                if (entry.State == State.Typing) End(entry, waiting);
                else if (entry.State == State.Waiting && entry.Field is { } field && !waiting.Contains(field)) waiting.Add(field);
            }
            return waiting;
        }
    }

    /// <summary>The field's text when its typing ended; null with a note when it could not be read.</summary>
    public void Complete(object field, string? text, string? note = null)
    {
        lock (_gate)
        {
            var entry = _entries.Skip(_published).FirstOrDefault(entry => entry.State == State.Waiting && ReferenceEquals(entry.Field, field));
            if (entry is null) return;
            if (text is { Length: > UiTestRecordProtocol.MaximumTextLength })
            {
                text = text[..UiTestRecordProtocol.MaximumTextLength];
                note ??= $"Only the first {UiTestRecordProtocol.MaximumTextLength:N0} characters of the text were kept.";
            }
            entry.Step = entry.Step with { Value = text, Note = note ?? entry.Step.Note };
            entry.State = State.Done;
        }
    }

    /// <summary>The steps not yet published, up to the first that still waits for its text; at most <paramref name="maximum"/>.</summary>
    public IReadOnlyList<UiTestRecordStep> TakeReady(int maximum = UiTestRecordProtocol.MaximumStepsPerNotification)
    {
        lock (_gate)
        {
            var ready = new List<UiTestRecordStep>();
            while (_published < _entries.Count && ready.Count < maximum && _entries[_published].State == State.Done)
                ready.Add(_entries[_published++].Step);
            return ready;
        }
    }

    /// <summary>Every step so far; a pending one as it stands, without its text.</summary>
    public IReadOnlyList<UiTestRecordStep> Snapshot()
    {
        lock (_gate) return [.. _entries.Select(entry => entry.Step)];
    }

    private void Append(UiTestRecordStep step, object? field, State state)
    {
        if (_entries.Count >= _maximum)
        {
            CapReached = true;
            return;
        }
        _entries.Add(new(step with { Sequence = ++_sequence, Value = state == State.Done ? step.Value : null }, field, state));
    }

    private List<object> EndTyping(object? except)
    {
        var ended = new List<object>();
        foreach (var entry in _entries.Skip(_published))
            if (entry.State == State.Typing && !ReferenceEquals(entry.Field, except)) End(entry, ended);
        return ended;
    }

    /// <summary>A password field's step needs no text and is done at once; any other waits for the caller to read the field.</summary>
    private static void End(Entry entry, List<object> ended)
    {
        if (entry.Step.Kind == UiTestRecordKinds.Secret)
        {
            entry.State = State.Done;
            return;
        }
        entry.State = State.Waiting;
        if (entry.Field is { } field && !ended.Contains(field)) ended.Add(field);
    }
}
