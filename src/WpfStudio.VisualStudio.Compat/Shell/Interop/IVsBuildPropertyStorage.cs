namespace Microsoft.VisualStudio.Shell.Interop;

/// <summary>
/// The properties of a project's file.
/// </summary>
public interface IVsBuildPropertyStorage
{
    int GetPropertyValue(string pszPropName, string pszConfigName, uint storage, out string pbstrPropValue);

    int SetPropertyValue(string pszPropName, string pszConfigName, uint storage, string pszPropValue);

    int RemoveProperty(string pszPropName, string pszConfigName, uint storage);

    int GetItemAttribute(uint item, string pszAttributeName, out string pbstrAttributeValue);

    int SetItemAttribute(uint item, string pszAttributeName, string pszAttributeValue);
}
