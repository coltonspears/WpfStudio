using WpfStudio.Profiling.Tracing;

namespace WpfStudio.Profiling.Tests.Tracing;

public sealed class FrameNamesTests
{
    [Theory]
    [InlineData("Shop.Orders.Hash(int32)", "Shop.Orders.Hash(int)")]
    [InlineData("Shop.Program.Main(class System.String[])", "Shop.Program.Main(string[])")]
    [InlineData("Shop.Waits+<AwaitWork>d__1.MoveNext()", "Shop.Waits.AwaitWork() [async]")]
    [InlineData("Shop.Inventory+<>c__DisplayClass1_0.<Contend>b__0()", "Shop.Inventory.Contend() [lambda]")]
    [InlineData("Shop.Report.<Build>g__Total|3_0(int32)", "Shop.Report.Build.Total(int) [local]")]
    [InlineData("System.Collections.Generic.Dictionary`2[System.UInt64,System.__Canon].get_Keys()", "System.Collections.Generic.Dictionary<ulong, T>.get_Keys()")]
    [InlineData("System.Threading.Monitor.Enter(class System.Object,bool&)", "System.Threading.Monitor.Enter(object, bool&)")]
    [InlineData("Shop.Cache..cctor()", "Shop.Cache..cctor()")]
    [InlineData("Shop.Text.Join(value class System.ReadOnlySpan`1<wchar>,unsigned int8*)", "Shop.Text.Join(ReadOnlySpan`1<char>, byte*)")]
    [InlineData("[code without a name in coreclr]", "[code without a name in coreclr]")]
    public void RuntimeNamesReadLikeTheSource(string raw, string expected) => Assert.Equal(expected, FrameNames.Display(raw));

    [Theory]
    [InlineData("System.Threading.Thread.Sleep(int32)", "Sleep")]
    [InlineData("System.Threading.Monitor.Enter_Slowpath(class System.Object)", "LockEnter")]
    [InlineData("System.Threading.Lock.EnterScope()", "LockEnter")]
    [InlineData("System.Threading.WaitHandle.WaitOneNoCheck(int32,bool,class System.Object,value class WaitHandleWaitSourceMap)", "Wait")]
    [InlineData("System.Threading.Tasks.Task`1[System.Int64].GetResultCore(bool)", "TaskWait")]
    [InlineData("System.Threading.Tasks.Task.SpinThenBlockingWait(int32,value class System.Threading.CancellationToken)", "TaskWait")]
    [InlineData("System.Threading.PortableThreadPool+WorkerThread.WorkerThreadStart()", "IdleOwner")]
    [InlineData("MS.Win32.UnsafeNativeMethods.GetMessageW(value class System.Windows.Interop.MSG&,value class System.Runtime.InteropServices.HandleRef,int32,int32)", "MessagePump")]
    [InlineData("System.Windows.Threading.Dispatcher.GetMessage(value class System.Windows.Interop.MSG&,int,int32,int32)", "MessagePump")]
    [InlineData("Interop+Sys.Read(class System.Runtime.InteropServices.SafeHandle,unsigned int8*,int32)", "Io")]
    [InlineData("dynamicClass.IL_STUB_PInvoke(int)", "Stub")]
    [InlineData("Shop.Orders.GetMessage()", "None")]
    [InlineData("Shop.Orders.Hash(int32)", "None")]
    public void FramesThatExplainAWaitAreRecognized(string raw, string expected) => Assert.Equal(expected, FrameNames.Role(FrameNames.Key(raw)).ToString());

    [Theory]
    [InlineData("System.Private.CoreLib", "/usr/share/dotnet/shared/Microsoft.NETCore.App/10.0.1/System.Private.CoreLib.dll", false)]
    [InlineData("PresentationFramework", @"C:\Program Files\dotnet\shared\Microsoft.WindowsDesktop.App\10.0.1\PresentationFramework.dll", false)]
    [InlineData("Newtonsoft.Json", @"C:\Program Files\dotnet\shared\Microsoft.AspNetCore.App\10.0.1\Newtonsoft.Json.dll", false)]
    [InlineData("System.Text.Json", @"C:\apps\shop\System.Text.Json.dll", false)]
    [InlineData("Shop.App", @"C:\apps\shop\Shop.App.dll", true)]
    [InlineData("Systematic", @"C:\apps\shop\Systematic.dll", true)]
    [InlineData("", "", false)]
    public void FrameworkModulesAreNotUserCode(string module, string path, bool expected) => Assert.Equal(expected, FrameNames.IsUserModule(module, path));

    [Fact]
    public void ProviderTextIsParsedLikeDotnetTrace()
    {
        var all = TraceRecorder.ParseProvider("MyCompany-Orders");
        Assert.Equal(("MyCompany-Orders", -1L, System.Diagnostics.Tracing.EventLevel.Verbose), (all.Name, all.Keywords, all.EventLevel));
        var full = TraceRecorder.ParseProvider("MyCompany-Orders:0x1F:4:EventCounterIntervalSec=1;Mode=fast");
        Assert.Equal(0x1FL, full.Keywords);
        Assert.Equal(System.Diagnostics.Tracing.EventLevel.Informational, full.EventLevel);
        Assert.Equal("1", full.Arguments!["EventCounterIntervalSec"]);
        Assert.Equal("fast", full.Arguments["Mode"]);
        Assert.Equal(System.Diagnostics.Tracing.EventLevel.Warning, TraceRecorder.ParseProvider("X::Warning").EventLevel);
        Assert.Contains("keyword mask", Assert.Throws<ArgumentException>(() => TraceRecorder.ParseProvider("X:zz")).Message);
        Assert.Contains("not a level", Assert.Throws<ArgumentException>(() => TraceRecorder.ParseProvider("X:1:9")).Message);
        Assert.Contains("key=value", Assert.Throws<ArgumentException>(() => TraceRecorder.ParseProvider("X:1:5:oops")).Message);
        Assert.Contains("already records", Assert.Throws<ArgumentException>(() => TraceRecorder.Providers(new(Providers: ["System.Runtime"]))).Message);
    }
}
