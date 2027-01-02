using WpfStudio.Extensions.Analysis;

namespace WpfStudio.Extensions.Tests.Analysis;

public sealed class ApiUseReaderTests
{
    private static readonly Lazy<AssemblyUse> Own = new(() => ApiUseReader.Read(File.ReadAllBytes(typeof(ApiUseReaderTests).Assembly.Location)) ?? throw new InvalidOperationException());

    [Fact]
    public void ReadAssemblyNamesItselfAndItsFramework()
    {
        Assert.Equal("WpfStudio.Extensions.Tests", Own.Value.Name);
        Assert.StartsWith(".NETCoreApp,Version=v10", Own.Value.Framework);
        Assert.Contains("WpfStudio.Extensions", Own.Value.References);
    }

    [Fact]
    public void ReadMethodsHaveTheirSignature()
    {
        Assert.Contains(Own.Value.Uses, use => use.Type == "WpfStudio.Extensions.Analysis.ApiUseReader" && use.Member == "Read" && use.Signature == "WpfStudio.Extensions.Analysis.AssemblyUse(System.Byte[])");
    }

    [Fact]
    public void ReadGenericTypesKeepTheirMembers()
    {
        Assert.Contains(Own.Value.Uses, use => use.Type == "System.Lazy`1" && use.Member == "get_Value" && use.Signature == "!0()");
    }

    [Fact]
    public void ReadXamlNamesItsTypesAndMembers()
    {
        var uses = Own.Value.Uses.Where(use => use.Kind == ApiUseKind.Name).ToList();

        Assert.Contains(uses, use => use.Type == "WpfStudio.Extensions.Packages.VsixLimits" && use.Member == "Default");
    }

    [Fact]
    public void ReadOtherFileIsNull() => Assert.Null(ApiUseReader.Read([1, 2, 3, 4]));
}
