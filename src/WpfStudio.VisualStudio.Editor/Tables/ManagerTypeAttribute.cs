using System.ComponentModel;
using Microsoft.VisualStudio.Utilities;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Says for which table a part is.
    /// </summary>
    public sealed class ManagerTypeAttribute : MultipleBaseMetadataAttribute
    {
        public ManagerTypeAttribute(string managerIdentifier)
        {
            ManagerIdentifiers = managerIdentifier;
        }

        [DefaultValue("")]
        public string ManagerIdentifiers { get; }
    }
}
