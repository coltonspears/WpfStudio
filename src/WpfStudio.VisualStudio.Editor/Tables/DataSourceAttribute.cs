using System.ComponentModel;
using Microsoft.VisualStudio.Utilities;

namespace Microsoft.VisualStudio.Shell.TableControl
{
    /// <summary>
    /// Says for which source a part is.
    /// </summary>
    public sealed class DataSourceAttribute : MultipleBaseMetadataAttribute
    {
        public DataSourceAttribute(string dataSource)
        {
            DataSources = dataSource;
        }

        [DefaultValue("")]
        public string DataSources { get; }
    }
}
