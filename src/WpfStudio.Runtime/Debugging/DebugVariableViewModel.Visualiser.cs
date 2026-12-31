using System.ComponentModel;
using WpfStudio.Core.Debugging.DebugVisualiser;

namespace WpfStudio.Runtime.Debugging;

/// <summary>What a value row needs to open in a visualiser: which one fits it, and how to read it again.</summary>
public sealed partial class DebugVariableViewModel
{
    /// <summary>An expression that reads this value again in its frame, as the adapter gave it; empty when it gave none.</summary>
    public string EvaluateName { get; internal set; } = "";
    /// <summary>The stop of the program this value was read at; its reference means nothing after that stop.</summary>
    internal int ReadAt { get; set; } = -1;
    /// <summary>The frame a watch or Immediate result was evaluated in; null for a member, read in the selected frame.</summary>
    internal int? FrameId { get; set; }

    /// <summary>The visualiser that has something to add to this row's one line: text for a string, a table for a collection.</summary>
    public DebugVisualiserKind VisualiserKind => IsError || ReadAt < 0 ? DebugVisualiserKind.None : DebugVisualiserClassifier.Classify(Type, Value, Reference > 0);
    /// <summary>Shows the row's View button.</summary>
    public bool CanVisualise => VisualiserKind != DebugVisualiserKind.None;
    public string VisualiserToolTip => VisualiserKind == DebugVisualiserKind.Table ? "View the items as a table" : "View the whole text, as text, JSON or XML";

    // A value changed while paused, by an assignment or a refresh, may become a string worth viewing or stop being one.
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(Value)) { base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(CanVisualise))); base.OnPropertyChanged(new PropertyChangedEventArgs(nameof(VisualiserToolTip))); }
    }
}
