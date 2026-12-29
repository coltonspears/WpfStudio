using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfStudio.Runtime.Debugging;

/// <summary>The call stack as the pane lists it: the program's own calls, with those of libraries between them as one row each.</summary>
public sealed partial class DebuggerViewModel
{
    /// <summary>A <see cref="DebugFrame"/> or an <see cref="ExternalFrames"/> per row.</summary>
    public ObservableCollection<object> StackRows { get; } = [];

    /// <summary>List every call, also those of libraries.</summary>
    [ObservableProperty]
    public partial bool ShowExternalCode { get; set; }

    /// <summary>The row the list has selected. A row of external code can be selected without leaving the frame that is shown.</summary>
    [ObservableProperty]
    public partial object? SelectedStackRow { get; set; }

    partial void OnShowExternalCodeChanged(bool value) => ShowStack();

    partial void OnSelectedStackRowChanged(object? value)
    {
        if (value is DebugFrame frame) SelectedFrame = frame;
    }

    /// <summary>Opens a row of external code in place.</summary>
    [RelayCommand]
    private void ShowExternalFrames(object? row)
    {
        if (row is not ExternalFrames external || StackRows.IndexOf(external) is not (>= 0 and var index)) return;
        StackRows.RemoveAt(index);
        foreach (var frame in external.Frames) StackRows.Insert(index++, frame);
    }

    /// <summary>Copies every call, as an exception's stack trace lists them.</summary>
    [RelayCommand]
    private void CopyCallStack()
    {
        var text = new StringBuilder();
        foreach (var frame in Frames)
        {
            text.Append("   at ").Append(frame.Name);
            if (frame.Location.Length > 0) text.Append(" in ").Append(frame.Path).Append(":line ").Append(frame.Line);
            text.AppendLine();
        }
        if (text.Length > 0) CopyCommand.Execute(text.ToString());
    }

    private void ShowStack()
    {
        StackRows.Clear();
        foreach (var row in ShowExternalCode ? Frames : ExternalFrames.Group(Frames)) StackRows.Add(row);
        SelectStackRow(SelectedFrame);
    }

    /// <summary>Shows the frame in the list, also one chosen elsewhere that is part of a row of external code.</summary>
    private void SelectStackRow(DebugFrame? frame)
    {
        if (frame is not null && !StackRows.Contains(frame))
            ShowExternalFrames(StackRows.OfType<ExternalFrames>().FirstOrDefault(row => row.Frames.Contains(frame)));
        SelectedStackRow = frame;
    }
}
