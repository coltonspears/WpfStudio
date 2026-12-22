using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Debugging.DebugThreads;

namespace WpfStudio.App.Features.DebugThreads;

/// <summary>A row of the Threads tab.</summary>
/// <param name="groupTitle">The group's header, with its size; empty without grouping.</param>
public sealed partial class DebugThreadsRow(DebugThreadsInfo info, string groupTitle, bool isCurrent) : ObservableObject
{
    public DebugThreadsInfo Info { get; } = info;
    public int Id => Info.Id;
    public string Name => DebugThreadsKinds.HasMeaningfulName(Info.Thread.Name) ? Info.Thread.Name.Trim() : "";
    public string Kind => Info.KindText;
    public string Doing => Info.Hint.Text;
    /// <summary>The frame that decided <see cref="Doing"/>, such as <c>Monitor.Enter</c>.</summary>
    public string DecidedBy => Info.DecidingFrame?.ShortName ?? "";
    public bool IsBlocked => Info.Hint.IsBlocked;
    public string TopFrame => Info.TopFrameText;
    public string GroupTitle { get; } = groupTitle;

    [ObservableProperty]
    public partial bool IsCurrent { get; set; } = isCurrent;

    /// <summary>The whole stack, top first, built when the row is first selected.</summary>
    public IReadOnlyList<DebugThreadsFrameRow> Frames => field ??= [.. Info.Thread.Frames.Select((frame, index) => new DebugThreadsFrameRow(Id, index, frame))];
}

/// <summary>A frame of the selected thread's stack.</summary>
public sealed record DebugThreadsFrameRow(int ThreadId, int Index, DebugThreadsFrame Frame)
{
    public string Name => Frame.Name;
    public string Location => Frame.Location;
    public bool HasSource => Frame.HasSource;
}

/// <summary>A node of the Stacks tab: a run of frames shared by the same threads, and where they part.</summary>
public sealed class DebugThreadsNodeRow
{
    public DebugThreadsNodeRow(DebugThreadsNode node, int currentThreadId, bool showRuntime)
    {
        Node = node;
        Lines = [.. DebugThreadsTree.Lines(node.Frames, showRuntime).Select(line => new DebugThreadsLineRow(line, line.Frame is { } frame ? node.Target(frame, currentThreadId) : null))];
        Children = [.. node.Children.Select(child => new DebugThreadsNodeRow(child, currentThreadId, showRuntime))];
    }

    public DebugThreadsNode Node { get; }
    public string Title => Node.Title;
    /// <summary>The ids of the threads, for the header's tooltip.</summary>
    public string ThreadIds => "Threads " + string.Join(", ", Node.Threads.Select(thread => thread.Id));
    public bool IsCurrentPath => Node.IsCurrentPath;
    public IReadOnlyList<DebugThreadsLineRow> Lines { get; }
    public IReadOnlyList<DebugThreadsNodeRow> Children { get; }
    /// <summary>Every node starts open: the outline is the point.</summary>
    public bool IsExpanded { get; set; } = true;
}

/// <summary>A line of a node: a frame to click, or a fold of runtime frames.</summary>
/// <param name="Target">The thread and frame a click selects; null for a fold.</param>
public sealed record DebugThreadsLineRow(DebugThreadsLine Line, (int ThreadId, int FrameIndex)? Target)
{
    public string Text => Line.Text;
    public string Location => Line.Frame?.Frame.Location ?? "";
    public bool HasSource => Line.Frame?.Frame.HasSource == true;
    public bool IsFolded => Line.IsFolded;
    /// <summary>The folded frames, one per line, for the fold's tooltip.</summary>
    public string FoldedNames => string.Join(Environment.NewLine, Line.Folded.Select(frame => frame.Frame.Name));
}

/// <summary>A choice of the Group by list.</summary>
public sealed record DebugThreadsGroupChoice(DebugThreadsGroupBy Value, string Label);
