using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell.Interop;
using WpfStudio.Extensibility.Ide;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// The status bar.
/// </summary>
/// <param name="status">WpfStudio's status bar.</param>
public sealed class StatusbarService(IIdeStatus status) : IVsStatusbar
{
    private readonly Dictionary<uint, IIdeProgress> _running = [];
    private uint _last;
    private int _frozen;

    /// <inheritdoc/>
    public int Clear() => SetText("");

    /// <inheritdoc/>
    public int SetText(string pszText)
    {
        // A frozen status bar keeps its text until whoever froze it lets go.
        if (_frozen == 0)
        {
            status.Text = pszText ?? "";
        }

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int Progress(ref uint pdwCookie, int fInProgress, string pwszLabel, uint nComplete, uint nTotal)
    {
        if (fInProgress == 0)
        {
            if (_running.Remove(pdwCookie, out var ended))
            {
                ended.Dispose();
            }

            return VSConstants.S_OK;
        }

        if (!_running.TryGetValue(pdwCookie, out var job))
        {
            _last++;
            pdwCookie = _last;
            job = status.Begin(pwszLabel ?? "");
            _running[pdwCookie] = job;
        }

        job.Report(pwszLabel ?? "", nTotal == 0 ? null : Math.Clamp(nComplete / (double)nTotal, 0, 1));

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int Animation(int fOnOff, ref object pvIcon) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int SetSelMode(ref object pvSelMode) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int SetInsMode(ref object pvInsMode) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int SetLineChar(ref object pvLine, ref object pvChar) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int SetXYWH(ref object pvX, ref object pvY, ref object pvW, ref object pvH) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int SetLineColChar(ref object pvLine, ref object pvCol, ref object pvChar) => VSConstants.S_OK;

    /// <inheritdoc/>
    public int IsCurrentUser(IVsStatusbarUser pUser, ref int pfCurrent)
    {
        pfCurrent = 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int SetColorText(string pszText, uint crForeColor, uint crBackColor) => SetText(pszText);

    /// <inheritdoc/>
    public int GetText(out string pszText)
    {
        pszText = status.Text;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int FreezeOutput(int fFreeze)
    {
        _frozen = fFreeze == 0 ? Math.Max(0, _frozen - 1) : _frozen + 1;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int IsFrozen(out int pfFrozen)
    {
        pfFrozen = _frozen > 0 ? 1 : 0;

        return VSConstants.S_OK;
    }

    /// <inheritdoc/>
    public int GetFreezeCount(ref int plCount)
    {
        plCount = _frozen;

        return VSConstants.S_OK;
    }
}
