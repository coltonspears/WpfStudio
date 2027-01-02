using WpfStudio.Extensions.Analysis;

namespace WpfStudio.Extensions.Tests.Analysis;

/// <summary>
/// Stands for a stand-in with members of each kind.
/// </summary>
public static class MarkedStandIn
{
    public static void Whole()
    {
    }

    [Support(ApiSupport.Partial, "only half")]
    public static void Half()
    {
    }

    [Support(ApiSupport.Unsupported)]
    public static void Refusing()
    {
    }
}
