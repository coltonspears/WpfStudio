namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// Something that can be shown, whichever technology draws it.
/// </summary>
public interface IVsUIElement
{
    int get_DataSource(out IVsUISimpleDataSource ppDataSource);

    int put_DataSource(IVsUISimpleDataSource pDataSource);

    int TranslateAccelerator(IVsUIAccelerator pAccel);

    int GetUIObject(out object ppUnk);
}
