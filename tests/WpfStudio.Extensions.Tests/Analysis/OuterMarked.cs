using WpfStudio.Extensions.Analysis;
using WpfStudio.Extensions.Tests.Analysis;

[assembly: TypeSupport(typeof(OuterMarked), ApiSupport.Partial, "only in tests")]

namespace WpfStudio.Extensions.Tests.Analysis;

/// <summary>
/// A type of someone else's, which can't carry its mark itself.
/// </summary>
public static class OuterMarked
{
    /// <summary>
    /// Is there.
    /// </summary>
    public static void Start()
    {
    }

    /// <summary>
    /// Has a mark of its own.
    /// </summary>
    [Support(ApiSupport.Unsupported)]
    public static void Stop()
    {
    }
}
