namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The user's fonts and colours.
/// </summary>
public interface IVsFontAndColorStorage
{
    int OpenCategory(ref Guid rguidCategory, uint fFlags);

    int CloseCategory();

    int GetFont(LOGFONTW[] pLOGFONT, FontInfo[] pInfo);

    int GetItem(string szName, ColorableItemInfo[] pInfo);
}
