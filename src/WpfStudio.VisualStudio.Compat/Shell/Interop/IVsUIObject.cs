namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// A piece of user interface data.
/// </summary>
public interface IVsUIObject
{
    int get_Type(out string pTypeName);

    int get_Format(out uint pdwDataFormat);

    int get_Data(out object pVar);

    int Equals(IVsUIObject pOtherObject, out bool pfAreEqual);
}
