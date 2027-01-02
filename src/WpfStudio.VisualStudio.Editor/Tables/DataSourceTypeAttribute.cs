using System.ComponentModel;
using Microsoft.VisualStudio.Utilities;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Says for which kind of source a part is.
    /// </summary>
    public sealed class DataSourceTypeAttribute : MultipleBaseMetadataAttribute
    {
        public DataSourceTypeAttribute(string dataSourceType)
        {
            DataSourceTypes = dataSourceType;
        }

        [DefaultValue("")]
        public string DataSourceTypes { get; }
    }
}
