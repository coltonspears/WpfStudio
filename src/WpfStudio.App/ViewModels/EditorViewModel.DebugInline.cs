using CommunityToolkit.Mvvm.ComponentModel;
using WpfStudio.Core.Debugging.DebugInline;

namespace WpfStudio.App.ViewModels;

/// <summary>The values of the stopped frame that the editor shows at the end of this file's lines while the debugger is stopped here.</summary>
public sealed partial class EditorViewModel
{
    /// <summary>
    /// Every line's note for the current stop, computed once by the shell (ShellViewModel.DebugInline.cs) and only read while
    /// drawing; null while the debugger is not stopped in this file or the values are turned off.
    /// </summary>
    [ObservableProperty]
    public partial DebugInlineNotes? DebugInlineNotes { get; set; }
}
