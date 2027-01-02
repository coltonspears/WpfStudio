namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The status bar.
/// </summary>
public interface IVsStatusbar
{
    int Clear();

    int SetText(string pszText);

    int Progress(ref uint pdwCookie, int fInProgress, string pwszLabel, uint nComplete, uint nTotal);

    int Animation(int fOnOff, ref object pvIcon);

    int SetSelMode(ref object pvSelMode);

    int SetInsMode(ref object pvInsMode);

    int SetLineChar(ref object pvLine, ref object pvChar);

    int SetXYWH(ref object pvX, ref object pvY, ref object pvW, ref object pvH);

    int SetLineColChar(ref object pvLine, ref object pvCol, ref object pvChar);

    int IsCurrentUser(IVsStatusbarUser pUser, ref int pfCurrent);

    int SetColorText(string pszText, uint crForeColor, uint crBackColor);

    int GetText(out string pszText);

    int FreezeOutput(int fFreeze);

    int IsFrozen(out int pfFrozen);

    int GetFreezeCount(ref int plCount);
}
