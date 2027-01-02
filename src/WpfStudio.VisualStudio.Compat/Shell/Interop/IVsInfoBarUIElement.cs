namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A message bar that can be shown.
/// </summary>
public interface IVsInfoBarUIElement : IVsUIElement
{
    new int get_DataSource(out IVsUISimpleDataSource ppDataSource);

    new int put_DataSource(IVsUISimpleDataSource pDataSource);

    new int TranslateAccelerator(IVsUIAccelerator pAccel);

    new int GetUIObject(out object ppUnk);

    int Advise(IVsInfoBarUIEvents eventSink, out uint cookie);

    int Unadvise(uint cookie);

    int Close();
}
