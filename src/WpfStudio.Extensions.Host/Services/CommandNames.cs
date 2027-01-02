using System.ComponentModel.Design;
using Microsoft.VisualStudio;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The names of the commands that Visual Studio has itself, by their numbers.
/// </summary>
internal static class CommandNames
{
    private static readonly Dictionary<int, string> Standard97 = new()
    {
        [15] = "Edit.Copy",
        [16] = "Edit.Cut",
        [17] = "Edit.Delete",
        [26] = "Edit.Paste",
        [29] = "Edit.Redo",
        [31] = "Edit.SelectAll",
        [43] = "Edit.Undo",
        [97] = "Edit.Find",
        [110] = "File.SaveSelectedItems",
        [179] = "Debug.StopDebugging",
        [216] = "File.NewProject",
        [217] = "File.OpenProject",
        [221] = "File.NewFile",
        [222] = "File.OpenFile",
        [224] = "File.SaveAll",
        [226] = "File.SaveSelectedItemsAs",
        [229] = "File.Exit",
        [248] = "Debug.StepInto",
        [249] = "Debug.StepOver",
        [250] = "Debug.StepOut",
        [255] = "Debug.ToggleBreakpoint",
        [264] = "Tools.Options",
        [295] = "Debug.Start",
        [368] = "Debug.StartWithoutDebugging",
        [882] = "Build.BuildSolution",
        [883] = "Build.RebuildSolution",
        [885] = "Build.CleanSolution",
        [935] = "Edit.GoToDefinition",
        [1915] = "Edit.FindAllReferences"
    };

    private static readonly Dictionary<int, string> Standard2K = new()
    {
        [58] = "Edit.Cut",
        [59] = "Edit.Copy",
        [60] = "Edit.Paste",
        [44] = "Edit.SelectAll",
        [71] = "Edit.Undo",
        [73] = "Edit.Redo",
        [98] = "Edit.CommentSelection",
        [99] = "Edit.UncommentSelection",
        [104] = "Edit.ParameterInfo",
        [107] = "Edit.CompleteWord",
        [108] = "Edit.ListMembers",
        [112] = "Edit.FormatSelection",
        [136] = "Edit.CommentSelection",
        [137] = "Edit.UncommentSelection",
        [143] = "Edit.FormatDocument",
        [1550] = "Refactor.Rename"
    };

    /// <summary>
    /// Finds the name of a command.
    /// </summary>
    /// <param name="id">The command's id.</param>
    /// <returns>The name, or null when it isn't one that WpfStudio knows.</returns>
    public static string? Of(CommandID id)
    {
        if (id.Guid == VSConstants.GUID_VSStandardCommandSet97)
        {
            return Standard97.GetValueOrDefault(id.ID);
        }

        return id.Guid == VSConstants.VSStd2K ? Standard2K.GetValueOrDefault(id.ID) : null;
    }

    /// <summary>
    /// The command with a name, or null.
    /// </summary>
    /// <param name="name">The name.</param>
    public static CommandID? IdOf(string name)
    {
        foreach (var (id, known) in Standard97)
        {
            if (known.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return new CommandID(VSConstants.GUID_VSStandardCommandSet97, id);
            }
        }

        foreach (var (id, known) in Standard2K)
        {
            if (known.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return new CommandID(VSConstants.VSStd2K, id);
            }
        }

        return null;
    }
}
