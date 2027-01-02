using WpfStudio.Extensions.Analysis;

namespace WpfStudio.Extensions.Tests.Analysis;

public sealed class PlatformCatalogTests
{
    [Theory]
    [InlineData("mscorlib", "System.String", "get_Length", "System.Int32()")]
    [InlineData("System", "System.Diagnostics.Process", "Start", "System.Diagnostics.Process(System.Diagnostics.ProcessStartInfo)")]
    [InlineData("PresentationFramework", "System.Windows.Controls.Button", "get_Visibility", "System.Windows.Visibility()")]
    [InlineData("System.Core", "System.Linq.Enumerable", "ToList", "System.Collections.Generic.List`1<!!0>(System.Collections.Generic.IEnumerable`1<!!0>)`1")]
    public void CheckWhatNetFrameworkAndNetShareWorks(string assembly, string type, string member, string signature) =>
        Assert.Equal(ApiSupport.Works, Check(new ApiUse(assembly, type, member, signature, ApiUseKind.Method)).Support);

    [Theory]
    [InlineData("mscorlib", "System.Runtime.Remoting.RemotingServices")]
    [InlineData("System.ServiceModel", "System.ServiceModel.ServiceHost")]
    public void CheckWhatOnlyNetFrameworkHasIsMissing(string assembly, string type) =>
        Assert.Equal(ApiSupport.Missing, Check(new ApiUse(assembly, type, "", "", ApiUseKind.Type)).Support);

    [Theory]
    [InlineData("System.Collections.ICollection", ApiSupport.Works)]
    [InlineData("System.Collections.IList", ApiSupport.Missing)]
    public void CheckMethodOfAnInterfaceIsNotLookedForInTheOnesItExtends(string type, ApiSupport support) =>
        Assert.Equal(support, Check(new ApiUse("mscorlib", type, "get_Count", "System.Int32()", ApiUseKind.Method)).Support);

    [Fact]
    public void CheckAnotherOverloadSaysSo()
    {
        var answer = Check(new ApiUse("mscorlib", "System.String", "Trim", "System.String(System.Guid)", ApiUseKind.Method));

        Assert.Equal(ApiSupport.Missing, answer.Support);
        Assert.Contains("another form", answer.Note, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(nameof(MarkedStandIn.Whole), ApiSupport.Works, "")]
    [InlineData(nameof(MarkedStandIn.Half), ApiSupport.Partial, "only half")]
    [InlineData(nameof(MarkedStandIn.Refusing), ApiSupport.Unsupported, "")]
    public void CheckStandInAnswersWithItsMark(string member, ApiSupport support, string note)
    {
        using var catalog = new PlatformCatalog([], [typeof(MarkedStandIn).Assembly.Location]);
        var use = new ApiUse("Microsoft.VisualStudio.Shell.15.0", typeof(MarkedStandIn).FullName ?? "", member, "System.Void()", ApiUseKind.Method);

        Assert.Equal(new SupportAnswer(support, note), catalog.Check(use));
    }

    [Theory]
    [InlineData("", ApiUseKind.Type, ApiSupport.Partial, "only in tests")]
    [InlineData(nameof(OuterMarked.Start), ApiUseKind.Method, ApiSupport.Partial, "only in tests")]
    [InlineData(nameof(OuterMarked.Stop), ApiUseKind.Method, ApiSupport.Unsupported, "")]
    public void CheckMarkOnTheAssemblyCountsForTheType(string member, ApiUseKind kind, ApiSupport support, string note)
    {
        using var catalog = new PlatformCatalog([], [typeof(OuterMarked).Assembly.Location]);
        var use = new ApiUse("Microsoft.VisualStudio.Shell.15.0", typeof(OuterMarked).FullName ?? "", member, kind == ApiUseKind.Type ? "" : "System.Void()", kind);

        Assert.Equal(new SupportAnswer(support, note), catalog.Check(use));
    }

    [Fact]
    public void CheckFollowsATypeThatAStandInPassesOn()
    {
        using var catalog = PlatformCatalog.OfThisProcess([typeof(Microsoft.VisualStudio.Shell.Package).Assembly.Location]);
        var use = new ApiUse("Microsoft.VisualStudio.Extensibility", "System.Runtime.CompilerServices.IsExternalInit", "", "", ApiUseKind.Type);

        Assert.Equal(ApiSupport.Works, catalog.Check(use).Support);
    }

    private static SupportAnswer Check(ApiUse use)
    {
        using var catalog = PlatformCatalog.OfThisProcess([]);

        return catalog.Check(use);
    }
}
