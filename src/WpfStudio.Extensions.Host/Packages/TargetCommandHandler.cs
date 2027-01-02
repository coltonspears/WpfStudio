using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using WpfStudio.Extensibility.Contributions;
using WpfStudio.Extensions.Menus;
using WpfStudio.Extensions.Translation;

namespace WpfStudio.Extensions.Host.Packages;

/// <summary>
/// Runs a command through a command target of an extension.
/// </summary>
/// <param name="target">The target.</param>
/// <param name="id">The command.</param>
/// <param name="flags">What the extension's command table says about the command.</param>
internal sealed class TargetCommandHandler(IOleCommandTarget target, CommandID id, CommandFlags flags) : ICommandHandler
{
    private const int LongestText = 256;

    private static readonly int s_textStart = (int)Marshal.OffsetOf<OLECMDTEXT>(nameof(OLECMDTEXT.rgwz));

    /// <summary>
    /// Whether the target has such a command.
    /// </summary>
    public bool IsKnown => Ask().State.HasFlag(OLECMDF.OLECMDF_SUPPORTED);

    /// <inheritdoc/>
    public void Refresh(ContributedCommand command)
    {
        var answer = Ask();
        command.IsVisible = (answer.State & (OLECMDF.OLECMDF_INVISIBLE | OLECMDF.OLECMDF_DEFHIDEONCTXTMENU)) == 0;
        command.IsEnabled = answer.State.HasFlag(OLECMDF.OLECMDF_ENABLED);
        command.IsChecked = answer.State.HasFlag(OLECMDF.OLECMDF_LATCHED);
        if (answer.Text.Length > 0)
        {
            command.Title = MenuTitle.Plain(answer.Text);
        }
    }

    /// <inheritdoc/>
    public Task RunAsync(ContributedCommand command, string? argument, CancellationToken cancellationToken = default)
    {
        var group = id.Guid;
        Marshal.ThrowExceptionForHR(target.Exec(ref group, (uint)id.ID, (uint)OLECMDEXECOPT.OLECMDEXECOPT_DODEFAULT, 0, 0));

        return Task.CompletedTask;
    }

    private Answer Ask()
    {
        var group = id.Guid;
        OLECMD[] asked = [new OLECMD { cmdID = (uint)id.ID }];

        // Extensions take a place for the text as a wish for one, so only commands that change theirs get it.
        var text = flags.HasFlag(CommandFlags.TextChanges) ? NewText() : 0;
        try
        {
            var result = target.QueryStatus(ref group, 1, asked, text);

            return new Answer(result == VSConstants.S_OK ? (OLECMDF)asked[0].cmdf : 0, TextIn(text));
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
        }
    }

    private static nint NewText()
    {
        var text = Marshal.AllocCoTaskMem(s_textStart + ((LongestText + 1) * sizeof(char)));
        Marshal.StructureToPtr(new OLECMDTEXT { cmdtextf = (uint)OLECMDTEXTF.OLECMDTEXTF_NAME, cwBuf = LongestText }, text, fDeleteOld: false);

        return text;
    }

    private static string TextIn(nint text)
    {
        if (text == 0)
        {
            return "";
        }

        var length = (int)Math.Min(Marshal.PtrToStructure<OLECMDTEXT>(text).cwActual, LongestText);

        // Some count the zero at the end, and some don't.
        return Marshal.PtrToStringUni(text + s_textStart, length).TrimEnd('\0');
    }

    private sealed record Answer(OLECMDF State, string Text);
}
