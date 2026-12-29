using System.Diagnostics;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>The uses of the symbol at the caret in its own file.</summary>
public sealed class SymbolUsesTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-SymbolUses-" + Guid.NewGuid().ToString("N"));
    private string Project => Path.Combine(_directory, "Library.csproj");
    private string Source => Path.Combine(_directory, "Code.cs");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllTextAsync(Project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Source, "");
        using var restore = Process.Start(new ProcessStartInfo("dotnet", "restore --nologo -v q") { WorkingDirectory = _directory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await restore.WaitForExitAsync();
        Assert.Equal(0, restore.ExitCode);
    }

    public Task DisposeAsync()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch (IOException)
        {
            // A handle that closes late leaves a folder in the temporary directory.
        }
        return Task.CompletedTask;
    }

    // '|' is the caret. A use is in «», and one that writes in «!».
    private static readonly (string Name, string Code)[] Cases =
    [
        ("a local, and not a member or a comment of its name", """
            class A
            {
                int total;
                int Sum(int[] items)
                {
                    var «!to|tal» = 0; // total
                    foreach (var item in items) «!total» += item;
                    «!total»++;
                    return «total» + this.total + "total".Length;
                }
            }
            """),
        ("the field behind the local", """
            class A
            {
                int «total»;
                void Set(int total) { this.«!to|tal» = total; Other(ref this.«!total», out _); }
                void Other(ref int a, out int b) => b = a;
            }
            """),
        ("one overload", """
            class A
            {
                void «Run»() { }
                void Run(int times) { «Ru|n»(); Run(2); }
            }
            """),
        ("a type with its constructor", """
            /// <summary>See <see cref="«Order»"/>.</summary>
            class «Or|der»
            {
                public «Order»() { }
                static «Order» Make() => new «Order»();
                static object Order2 = nameof(«Order»);
            }
            """),
        ("an attribute without its ending", """
            class «MarkAttr|ibute» : System.Attribute { }
            [«Mark»] class A { }
            [«MarkAttribute»] class Mark { }
            """),
        ("an override with what it overrides", """
            class A { public virtual void «Draw»() { } }
            class B : A { public override void «Dr|aw»() => base.«Draw»(); }
            """),
        ("the parameter of a record with its property", """
            record Point(int «X|», int Y)
            {
                int Twice => «X» * 2;
                Point Moved(Point by) => this with { «!X» = by.«X» };
            }
            """),
        ("a parameter, also where the documentation names it", """
            class A
            {
                /// <param name="«count»">How many.</param>
                void Run(int «count») { int other = «count|»; Run(«count»: 3); }
            }
            """),
        ("a generic method of any types", """
            static class A
            {
                static T «Same»<T>(this T value) => value;
                static void Use() { 1.«Same»(); "a".«Sa|me»(); «Same»<object>(null); }
            }
            """),
        ("the ways out of a method, without those of a function in it", """
            class A
            {
                int Run(int a)
                {
                    if (a < 0) «throw» new System.Exception();
                    System.Func<int> other = () => { return 2; };
                    if (a > 0) «ret|urn» 1;
                    «return» other();
                }
            }
            """),
        ("an async method with its awaits", """
            class A
            {
                «async» System.Threading.Tasks.Task Run()
                {
                    «aw|ait» System.Threading.Tasks.Task.Yield();
                    System.Func<System.Threading.Tasks.Task> other = async () => await System.Threading.Tasks.Task.Delay(1);
                    «await» other();
                }
            }
            """),
        ("a loop with what leaves it", """
            class A
            {
                void Run(int[] items)
                {
                    «for|each» (var item in items)
                    {
                        if (item == 1) «continue»;
                        while (true) break;
                        switch (item)
                        {
                            case 2: break;
                            case 3: «continue»;
                        }
                        «break»;
                    }
                }
            }
            """),
        ("the branches of an if", """
            class A
            {
                int Run(int a)
                {
                    «if» (a == 1) { if (a == 2) return 0; else return 3; }
                    «else» «i|f» (a == 2) return 2;
                    «else» return 3;
                }
            }
            """),
        ("a switch from one of its breaks", """
            class A
            {
                void Run(int a)
                {
                    «switch» (a)
                    {
                        «case» 1: «break|»;
                        «default»: «break»;
                    }
                }
            }
            """),
        ("the directives of one condition", """
            «#if» DEBUG
            #region Inner
            #endregion
            «#el|se»
            «#endif»
            class A { }
            """),
        ("both variables of a deconstruction", """
            class A
            {
                void Swap() { var («!lo|w», high) = (1, 2); («!low», high) = (high, «low»); }
            }
            """),
    ];

    [Fact]
    public async Task FindsWhatIsTheSameSymbolAndNothingElse()
    {
        await using var engine = new WorkspaceClient();
        await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        var version = 0;
        foreach (var (name, marked) in Cases)
        {
            var code = marked.Replace("|", "").Replace("«!", "").Replace("«", "").Replace("»", "");
            var before = marked[..marked.IndexOf('|')];
            var caret = before.Replace("«!", "").Replace("«", "").Replace("»", "").Length;
            Assert.True((await engine.UpdateDocumentAsync(new(Source, code, ++version, Analyze: false))).Accepted);

            var found = await engine.GetSymbolUsesAsync(new(Source, caret, version));

            Assert.True(found is not null, name);
            var shown = code;
            foreach (var use in found.Uses.Reverse()) shown = shown.Insert(use.Start + use.Length, "»").Insert(use.Start, use.IsWrite ? "«!" : "«");
            Assert.True(marked.Replace("|", "") == shown, $"{name}:\n{shown}");
        }
    }

    [Fact]
    public async Task ANameIsGivenInFull()
    {
        const string code = """
            using System.Linq;
            namespace Shop.Orders;
            class Order<T>
            {
                enum State { Open }
                public Order(int first) { }
                int Count(int[] items) => items.Where(item => item > first).Count() + (int)State.Open;
            }
            """;
        await using var engine = new WorkspaceClient();
        await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        await engine.UpdateDocumentAsync(new(Source, code, 1, Analyze: false));
        foreach (var (at, name) in new[]
        {
            ("Order<T>", "Shop.Orders.Order<T>"), ("Order(int", "Shop.Orders.Order<T>"), ("Count(int", "Shop.Orders.Order<T>.Count"), ("Open;", "Shop.Orders.Order<T>.State.Open"),
            ("Where", "System.Linq.Enumerable.Where<TSource>"), ("items.Where", "items"), ("=> items", null), ("Orders;", "Shop.Orders"),
        })
        {
            Assert.Equal(name, await engine.GetQualifiedNameAsync(new(Source, code.IndexOf(at, StringComparison.Ordinal), 1)));
        }
    }

    [Theory]
    [InlineData("class A { v|oid Run() { } }")]
    [InlineData("class A { int Run() { ret|urn 1; } }")]
    [InlineData("class A { void Run(int a) { switch (a) { case 1: a = def|ault; break; } } }")]
    [InlineData("class A { void Run() { va|r a = 1; } }")]
    [InlineData("class A { void Run() { }  |  }")]
    [InlineData("class A { Missi|ng Run() => null; }")]
    [InlineData("// class|\nclass A { }")]
    public async Task ThereIsNothingToFindWhereNoSymbolIsNamed(string marked)
    {
        await using var engine = new WorkspaceClient();
        await engine.LoadAsync(new LoadWorkspaceRequest(Project));
        await engine.UpdateDocumentAsync(new(Source, marked.Replace("|", ""), 1, Analyze: false));
        Assert.Null(await engine.GetSymbolUsesAsync(new(Source, marked.IndexOf('|'), 1)));
    }
}
