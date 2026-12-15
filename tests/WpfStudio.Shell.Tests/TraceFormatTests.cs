using WpfStudio.App.Features.Performance;

namespace WpfStudio.Shell.Tests;

public sealed class TraceFormatTests
{
    [Theory]
    [InlineData("Shop.Orders.Hash(int)", "Orders.Hash(int)", "Shop", "Hash")]
    [InlineData("Shop.Billing.Invoices.Total(Shop.Billing.Invoice, decimal)", "Invoices.Total(Shop.Billing.Invoice, decimal)", "Shop.Billing", "Total")]
    [InlineData("System.Collections.Generic.Dictionary<ulong, T>.get_Keys()", "Dictionary<ulong, T>.get_Keys()", "System.Collections.Generic", "get_Keys")]
    [InlineData("Shop.Cache..cctor()", "Cache..cctor()", "Shop", ".cctor")]
    [InlineData("Shop.Waits.AwaitWork() [async]", "Waits.AwaitWork() [async]", "Shop", "AwaitWork")]
    [InlineData("Program.Main(string[])", "Program.Main(string[])", "", "Main")]
    [InlineData("[code without a name in coreclr]", "[code without a name in coreclr]", "", "[code without a name in coreclr]")]
    public void AMethodNameSplitsIntoItsTypeAndItsNamespace(string method, string shortName, string @namespace, string simple) =>
        Assert.Equal((shortName, @namespace, simple), TraceFormat.Name(method));

    [Theory]
    [InlineData("Shop.Orders.Hash(int)", "Orders", "Hash")]
    [InlineData("Shop.Waits.AwaitWork() [async]", "Waits", "AwaitWork")]
    [InlineData("Shop.Inventory.Contend() [lambda]", "Inventory", "Contend")]
    // A local function is declared inside the method it is named after.
    [InlineData("Shop.Report.Build.Total(int) [local]", "Report", "Build")]
    [InlineData("Shop.Cache..cctor()", "Cache", "Cache")]
    [InlineData("Shop.Cache..ctor(int)", "Cache", "Cache")]
    [InlineData("System.Collections.Generic.Dictionary<ulong, T>.get_Keys()", "Dictionary", "Keys")]
    [InlineData("Shop.Outer+Inner.Run()", "Inner", "Run")]
    [InlineData("Shop.Box`1.Open()", "Box", "Open")]
    [InlineData("[code without a name in coreclr]", "", "")]
    public void TheDeclarationToFindIsTheTypeAndTheMemberAsSourceNamesThem(string method, string type, string member) =>
        Assert.Equal((type, member), TraceFormat.Declaration(method));

    [Theory]
    [InlineData(0.001, "0 ms")]
    [InlineData(0.42, "0.42 ms")]
    [InlineData(18.4, "18 ms")]
    [InlineData(1240, "1.24 s")]
    [InlineData(125_000, "2 min 05 s")]
    public void ADurationIsWrittenAtThePrecisionAReaderCanUse(double ms, string expected) =>
        Assert.Equal(expected.Replace(".", System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator), TraceFormat.Ms(ms));

    [Theory]
    [InlineData(0, "0%")]
    [InlineData(0.0004, "<0.1%")]
    [InlineData(0.034, "3.4%")]
    [InlineData(0.875, "88%")]
    public void AShareIsWrittenAsAPercentage(double share, string expected) =>
        Assert.Equal(expected.Replace("3.4", 3.4.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture)), TraceFormat.Percent(share));
}
