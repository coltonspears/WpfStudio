using System.Collections.Generic;
using Microsoft.VisualStudio.Text;
using WpfStudio.Extensions.Analysis;

namespace Microsoft.VisualStudio.Language.CodeLens;

/// <summary>
/// Where a declaration is now.
/// </summary>
/// <param name="applicableSpan">Its place in the text.</param>
/// <param name="properties">More about it.</param>
public sealed class CodeLensDescriptorContext(Span? applicableSpan, IDictionary<object, object> properties)
{
    /// <summary>
    /// For extensions that don't ask where the declaration is.
    /// </summary>
    internal static CodeLensDescriptorContext None { get; } = new(null, new Dictionary<object, object>());

    /// <summary>
    /// Its place in the text.
    /// </summary>
    public Span? ApplicableSpan { get; } = applicableSpan;

    /// <summary>
    /// More about it.
    /// </summary>
    [Support(ApiSupport.Partial, "WpfStudio puts nothing in there.")]
    public IDictionary<object, object> Properties { get; } = properties;
}
