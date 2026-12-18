using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.FindSymbols;
using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Find unused code over C#: what is found, why, and every rule that keeps a declaration off the list.</summary>
public sealed class UnusedCodeFinderTests
{
    private static Task<UnusedCodeAnalysis> FindAsync(string code, UnusedCodeSettings? settings = null) => new UnusedCodeFixture().Code(code).FindAsync(settings);

    // ------------------------------------------------------------------ each kind

    [Fact]
    public async Task FindsAnUnusedPrivateMethod()
    {
        var result = await FindAsync("class Shop { public void Sell() => Log(); void Log() {} void Spare(int count) {} static void Main() => new Shop().Sell(); }");
        var spare = result.Single("Spare");
        Assert.Equal((UnusedCodeKinds.Method, "Spare(int)", "Shop", "private", true), (spare.Kind, spare.Display, spare.Container, spare.Accessibility, spare.CanRemove));
        Assert.Equal(UnusedCodeGroups.Unused, spare.Group);
        Assert.Equal(1, spare.Line);
        result.Lacks("Log", "Sell", "Shop", "Main");
    }

    [Fact]
    public async Task FindsAnUnusedInternalClassWithItsKind()
    {
        var result = await FindAsync("namespace Store; internal class Ledger { public int Total; } static class Program { static void Main() {} }");
        var ledger = result.Single("Ledger");
        Assert.Equal((UnusedCodeKinds.Type, "Class", "Store", "internal"), (ledger.Kind, ledger.TypeKind, ledger.Container, ledger.Accessibility));
        // Its members go with it rather than being listed one by one.
        result.Lacks("Total");
    }

    [Fact]
    public async Task FindsUnusedPropertiesFieldsAndEvents()
    {
        var result = await FindAsync("""
            class Model
            {
                int _count;
                string Title { get; set; } = "";
                event System.EventHandler? Changed;
                static void Main() { var model = new Model(); }
            }
            """);
        Assert.Equal(UnusedCodeKinds.Field, result.Single("_count").Kind);
        Assert.Equal(UnusedCodeKinds.Property, result.Single("Title").Kind);
        Assert.Equal(UnusedCodeKinds.Event, result.Single("Changed").Kind);
    }

    [Fact]
    public async Task NamesEachKindOfType()
    {
        var result = await FindAsync("""
            interface IShape {}
            struct Point {}
            record Money(decimal Amount);
            enum Color { Red }
            delegate void Done();
            static class Program { static void Main() {} }
            """);
        Assert.Equal("Interface", result.Single("IShape").TypeKind);
        Assert.Equal("Struct", result.Single("Point").TypeKind);
        Assert.Equal("Record", result.Single("Money").TypeKind);
        Assert.Equal("Enum", result.Single("Color").TypeKind);
        Assert.Equal("Delegate", result.Single("Done").TypeKind);
    }

    [Fact]
    public async Task EnumMembersAreCheckedOnlyWhenAsked()
    {
        const string code = "enum Size { Small, Large } static class Program { static void Main() { var size = Size.Small; } }";
        (await FindAsync(code)).Lacks("Large");
        var asked = await FindAsync(code, new(EnumMembers: true));
        Assert.Equal(UnusedCodeKinds.EnumMember, asked.Single("Large").Kind);
        asked.Lacks("Small", "Size");
    }

    [Fact]
    public async Task ACallKeepsAMethodAndOnlyTheUnusedOverloadIsListed()
    {
        var result = await FindAsync("class Printer { void Print(int value) {} void Print(string value) {} static void Main() => new Printer().Print(1); }");
        var spare = result.Single("Print");
        Assert.Equal("Print(string)", spare.Display);
    }

    [Fact]
    public async Task ARecursiveMethodIsUsedOnlyByItself()
    {
        var result = await FindAsync("class Math { int Factorial(int n) => n <= 1 ? 1 : n * Factorial(n - 1); static void Main() => new Math(); }");
        result.Unused("Factorial", "Only its own members refer to it");
    }

    [Fact]
    public async Task ATypeNamedOnlyInsideItselfIsUsedOnlyByItsOwnMembers()
    {
        var result = await FindAsync("class Node { Node? Next; static Node Create() => new Node(); } static class Program { static void Main() {} }");
        result.Unused("Node", "Only its own members refer to it");
    }

    [Fact]
    public async Task DocumentationAloneDoesNotKeepADeclaration()
    {
        var result = await FindAsync("""
            /// <summary>See <see cref="Helper.Run"/> and <see cref="Helper"/>.</summary>
            static class Program { static void Main() {} }
            static class Helper { public static void Run() {} }
            """);
        result.Unused("Helper", "Only documentation refers to it");
    }

    [Fact]
    public async Task NameofTypeofAndAttributeUsesKeepDeclarations()
    {
        var result = await FindAsync("""
            using System;
            [AttributeUsage(AttributeTargets.All)] sealed class TagAttribute : Attribute {}
            class Target { public int Size; }
            class Other {}
            [Tag] static class Program { static void Main() { Console.WriteLine(nameof(Target.Size)); Console.WriteLine(typeof(Other)); } }
            """);
        result.Lacks("TagAttribute", "Target", "Size", "Other");
    }

    [Fact]
    public async Task AnExtensionClassIsUsedThroughItsMethods()
    {
        var result = await FindAsync("""
            static class TextExtensions { public static string Shout(this string text) => text.ToUpperInvariant(); public static string Whisper(this string text) => text; }
            static class Program { static void Main() => System.Console.WriteLine("hi".Shout()); }
            """);
        result.Lacks("TextExtensions", "Shout");
        result.Unused("Whisper");
    }

    [Fact]
    public async Task ConstructedGenericUsesKeepTheGenericDefinition()
    {
        var result = await FindAsync("""
            class Box<T> { public T? Value { get; set; } public void Clear() {} }
            static class Program { static void Main() { var box = new Box<int>(); System.Console.WriteLine(box.Value); } }
            """);
        result.Lacks("Box", "Value");
        result.Unused("Clear");
    }

    [Fact]
    public async Task AnInterfaceUsedAsABaseIsKeptAndAnUnusedOneIsNot()
    {
        var result = await FindAsync("interface IUsed {} interface ISpare {} class Impl : IUsed {} static class Program { static void Main() => System.Console.WriteLine(new Impl()); }");
        result.Lacks("IUsed", "Impl");
        result.Unused("ISpare");
    }

    // ------------------------------------------------------------------ never reported

    [Fact]
    public async Task EntryPointsAreNeverReported()
    {
        var result = await FindAsync("class Program { static void Main(string[] args) {} }");
        result.Lacks("Program", "Main");
    }

    [Fact]
    public async Task OverridesAndTheMembersTheyOverrideAreNeverReported()
    {
        var result = await FindAsync("""
            abstract class Shape { public abstract double Area(); protected virtual void Draw() {} }
            class Square : Shape { public override double Area() => 1; protected override void Draw() {} public override string ToString() => "square"; }
            static class Program { static void Main() => System.Console.WriteLine(new Square()); }
            """);
        result.Lacks("Area", "Draw", "ToString", "Shape", "Square");
    }

    [Fact]
    public async Task InterfaceImplementationsAndInterfaceMembersAreNeverReported()
    {
        var result = await FindAsync("""
            interface IStore { void Save(); int Count { get; } }
            interface IClock { System.DateTime Now(); }
            class Store : IStore, IClock { public void Save() {} public int Count => 0; System.DateTime IClock.Now() => default; }
            static class Program { static void Main() { IStore store = new Store(); } }
            """);
        result.Lacks("Save", "Count", "Now", "Store", "IStore");
    }

    [Fact]
    public async Task MembersTheCompilerCallsByPatternAreNeverReported()
    {
        var result = await FindAsync("""
            using System.Collections;
            class Bag : IEnumerable
            {
                public void Add(int item) {}
                public IEnumerator GetEnumerator() => null!;
                public void Deconstruct(out int a, out int b) { a = 0; b = 0; }
                public Awaiter GetAwaiter() => default;
                public void Dispose() {}
                public static Bag operator +(Bag left, Bag right) => left;
                public static implicit operator int(Bag bag) => 0;
                public int this[int index] => index;
                public Bag() {}
                static Bag() {}
                ~Bag() {}
            }
            struct Awaiter { }
            static class Program { static void Main() => System.Console.WriteLine(new Bag()); }
            """);
        result.Lacks("Add", "GetEnumerator", "Deconstruct", "GetAwaiter", "Dispose", "op_Addition", "op_Implicit", "this[]", ".ctor", ".cctor", "Finalize");
    }

    [Fact]
    public async Task AnyAttributeButADescriptiveOneKeepsADeclaration()
    {
        var result = await FindAsync("""
            using System;
            [AttributeUsage(AttributeTargets.All)] sealed class ExportAttribute : Attribute {}
            class Service
            {
                [Export] void Exported() {}
                [Obsolete("Use the other one")] void Described() {}
                [System.Text.Json.Serialization.JsonPropertyName("n")] int Serialized { get; set; }
            }
            static class Program { static void Main() => Console.WriteLine(new Service()); }
            """);
        result.Lacks("Exported", "Serialized", "ExportAttribute");
        result.Unused("Described");
    }

    [Fact]
    public async Task ATypeWithTestsOrAModuleInitializerIsKept()
    {
        var result = await FindAsync("""
            using System.Runtime.CompilerServices;
            [System.AttributeUsage(System.AttributeTargets.Method)] sealed class FactAttribute : System.Attribute {}
            class CartTests { [Fact] public void AddsItems() {} void Helper() {} }
            static class Startup { [ModuleInitializer] internal static void Initialize() {} }
            static class Program { static void Main() {} }
            """);
        result.Lacks("CartTests", "AddsItems", "Startup", "Initialize");
        result.Unused("Helper");
    }

    [Fact]
    public async Task MembersOfLaidOutOrSerializedTypesAreNeverReported()
    {
        var result = await FindAsync("""
            using System.Runtime.InteropServices;
            using System.Runtime.Serialization;
            [StructLayout(LayoutKind.Sequential)] struct Header { public int Size; public int Flags; }
            [DataContract] class Order { [DataMember] public int Id { get; set; } public int Note { get; set; } }
            static class Program { static void Main() { System.Console.WriteLine(new Header()); System.Console.WriteLine(new Order()); } }
            """);
        result.Lacks("Size", "Flags", "Note", "Id");
    }

    [Fact]
    public async Task RecordPositionalParametersAreNeverReported()
    {
        var result = await FindAsync("record Point(int X, int Y); static class Program { static void Main() => System.Console.WriteLine(new Point(1, 2)); }");
        result.Lacks("X", "Y", "Point");
    }

    [Fact]
    public async Task PublicMembersOfALibraryAreCheckedOnlyWhenAsked()
    {
        var fixture = new UnusedCodeFixture().Project("Lib").Code("namespace Lib; public class Api { public void Open() {} internal void Hidden() {} }", project: "Lib");
        var result = await fixture.FindAsync();
        result.Lacks("Api", "Open");
        result.Unused("Hidden");
        var asked = await fixture.FindAsync(new(LibraryPublicMembers: true));
        asked.Unused("Api");
    }

    [Fact]
    public async Task PublicMembersOfAnApplicationAreCheckedUnlessTurnedOff()
    {
        const string code = "public class Window { public void Open() {} } static class Program { static void Main() => System.Console.WriteLine(new Window()); }";
        (await FindAsync(code)).Unused("Open");
        (await FindAsync(code, new(ApplicationPublicMembers: false))).Lacks("Open");
    }

    [Fact]
    public async Task ProtectedMembersOfASealedTypeAreNotPublicSurface()
    {
        var fixture = new UnusedCodeFixture().Project("Lib").Code("namespace Lib; public sealed class Leaf { protected void Grow() {} } public class Branch { protected void Split() {} }", project: "Lib");
        var result = await fixture.FindAsync();
        result.Unused("Grow");
        result.Lacks("Split");
    }

    [Fact]
    public async Task GeneratedCodeIsNeverReported()
    {
        var result = await new UnusedCodeFixture()
            .Code("partial class View { void Spare() {} } static class Program { static void Main() => System.Console.WriteLine(new View()); }")
            .Code("partial class View { void Generated() {} } class Unused {}", "View.g.cs")
            .Code("// <auto-generated/>\nclass FromTool {}", "Tool.cs")
            .FindAsync();
        result.Lacks("Generated", "FromTool", "View");
        result.Unused("Spare");
    }

    [Fact]
    public async Task PartialMethodsAndExternMethodsAreNeverReported()
    {
        var result = await FindAsync("""
            partial class Model { partial void OnChanged(); partial void OnSaved(); partial void OnSaved() {} static extern void Beep(); }
            static class Program { static void Main() => System.Console.WriteLine(new Model()); }
            """);
        result.Lacks("OnChanged", "OnSaved", "Beep");
    }

    [Fact]
    public async Task DesignerShouldSerializeAndResetPairsAreNeverReported()
    {
        var result = await FindAsync("""
            class Control { public int Size { get; set; } bool ShouldSerializeSize() => true; void ResetSize() {} void ResetAll() {} }
            static class Program { static void Main() => System.Console.WriteLine(new Control().Size); }
            """);
        result.Lacks("ShouldSerializeSize", "ResetSize");
        result.Unused("ResetAll");
    }

    [Fact]
    public async Task AnApplicationClassIsNeverReported()
    {
        var result = await FindAsync("class App : System.Windows.Application {} class Program { static void Main() {} }");
        result.Lacks("App");
    }

    [Fact]
    public async Task DependencyPropertyPlumbingStandsOrFallsTogether()
    {
        var result = await FindAsync("""
            using System.Windows;
            class Gauge : FrameworkElement
            {
                public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(Gauge));
                public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
                public static readonly DependencyProperty SpareProperty = DependencyProperty.Register(nameof(Spare), typeof(double), typeof(Gauge));
                public double Spare { get => (double)GetValue(SpareProperty); set => SetValue(SpareProperty, value); }
            }
            static class Program { static void Main() { var gauge = new Gauge(); gauge.Value = 2; } }
            """);
        // Used from C#, the wrapper keeps the field; the unused property's field and wrapper only refer to each other, and both are listed.
        result.Lacks("ValueProperty", "Value");
        result.Unused("SpareProperty", "Only its own members refer to it");
        result.Unused("Spare", "Only its own members refer to it");
    }

    [Fact]
    public async Task ASiblingDeclaratorsInitializerIsAUse()
    {
        var result = await FindAsync("static class Program { static int first = 1, second = first, spare = 2; static void Main() => System.Console.WriteLine(second); }");
        result.Lacks("first", "second");
        result.Unused("spare");
    }

    [Fact]
    public async Task ADependencyPropertyRegisteredByAStringIsNotKeptByThatString()
    {
        var result = await FindAsync("""
            using System.Windows;
            class Gauge : FrameworkElement
            {
                public static readonly DependencyProperty SpareProperty = DependencyProperty.Register("Spare", typeof(double), typeof(Gauge));
                public double Spare { get => (double)GetValue(SpareProperty); set => SetValue(SpareProperty, value); }
                public void Show() => System.Console.WriteLine("Spare");
            }
            class Dial : FrameworkElement
            {
                public static readonly DependencyProperty AngleProperty = DependencyProperty.Register("Angle", typeof(double), typeof(Dial));
                public double Angle { get => (double)GetValue(AngleProperty); set => SetValue(AngleProperty, value); }
            }
            static class Program { static void Main() { new Gauge().Show(); _ = new Dial(); } }
            """);
        // Its own registration names Angle; nothing else does. Spare is also named in a string outside its declarations.
        result.Unused("AngleProperty", "Only its own members refer to it");
        Assert.Contains("string", result.Probably("Spare").Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAttachedPropertyUsedThroughItsAccessorKeepsItsField()
    {
        var result = await FindAsync("""
            using System.Windows;
            static class Dock
            {
                public static readonly DependencyProperty SideProperty = DependencyProperty.RegisterAttached("Side", typeof(int), typeof(Dock));
                public static int GetSide(DependencyObject target) => (int)target.GetValue(SideProperty);
                public static void SetSide(DependencyObject target, int value) => target.SetValue(SideProperty, value);
            }
            static class Program { static void Main() => Dock.SetSide(new DependencyObject(), 1); }
            """);
        result.Lacks("SideProperty", "GetSide", "SetSide", "Dock");
    }

    // ------------------------------------------------------------------ probably unused

    [Fact]
    public async Task ANameInAStringIsProbablyAUse()
    {
        var result = await FindAsync("""
            class Report { void Export() {} void Print() {} }
            static class Program { static void Main() => typeof(Report).GetMethod("Export")!.Invoke(new Report(), null); }
            """);
        var export = result.Probably("Export");
        Assert.Equal("Code.cs line 2", export.Where);
        Assert.Contains("string", export.Reason, StringComparison.Ordinal);
        result.Unused("Print");
    }

    [Fact]
    public async Task ANameInCodeAnIfLeavesOutIsProbablyAUse()
    {
        var result = await FindAsync("""
            class Trace { void Dump() {} }
            static class Program
            {
                static void Main()
                {
                    var trace = new Trace();
            #if NEVER_DEFINED
                    trace.Dump();
            #endif
                }
            }
            """);
        Assert.Contains("#if", result.Probably("Dump").Reason, StringComparison.Ordinal);
        Assert.Equal("Code.cs line 8", result.Single("Dump").Where);
    }

    [Fact]
    public async Task ADynamicUseIsProbablyAUse()
    {
        var result = await FindAsync("""
            class Robot { public void Wave() {} public void Dance() {} }
            static class Program { static void Main() { dynamic robot = new Robot(); robot.Wave(); } }
            """);
        Assert.Contains("could not tell", result.Probably("Wave").Reason, StringComparison.Ordinal);
        result.Unused("Dance");
    }

    [Fact]
    public async Task AMemberThatIsProbablyUsedKeepsItsTypeOffTheUnusedList()
    {
        var result = await FindAsync("""
            class Settings { public void Load() {} }
            static class Program { static void Main() { dynamic settings = new object(); settings.Load(); } }
            """);
        var settings = result.Probably("Settings");
        Assert.Contains("its member Load", settings.Reason, StringComparison.Ordinal);
        Assert.Equal("Code.cs line 2", settings.Where);
    }

    [Fact]
    public async Task CreatingTypesByReflectionMakesUnnamedDerivedTypesProbablyUsed()
    {
        var result = await FindAsync("""
            interface IPlugin {}
            class ExportPlugin : IPlugin {}
            class Plain {}
            static class Program { static void Main() { foreach (var type in typeof(Program).Assembly.GetTypes()) System.Console.WriteLine(type); } }
            """);
        var plugin = result.Probably("ExportPlugin");
        Assert.Equal("Code.cs line 4", plugin.Where);
        result.Unused("Plain");
    }

    [Fact]
    public async Task UnresolvedXamlIsReportedButTheWordsOfEveryFileStillDecide()
    {
        var result = await new UnusedCodeFixture().Code("class Spare {} class Shown {} static class Program { static void Main() {} }")
            .Xaml("<Grid xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><TextBlock Text=\"{Binding Shown}\" /></Grid>")
            .FindAsync(xamlLimits: ["XAML reference coverage exceeds the 512-file/context limit."]);
        result.Unused("Spare");
        Assert.Equal("View.xaml line 1", result.Probably("Shown").Where);
        Assert.Contains(result.Limits, limit => limit.Contains("512", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnUnreadableXamlFileMakesEverythingOnlyProbablyUnused()
    {
        var result = await new UnusedCodeFixture().Code("class Spare {} static class Program { static void Main() {} }").Xaml(UnusedCodeFixture.Unreadable).FindAsync();
        Assert.Contains("could not be read", result.Probably("Spare").Reason, StringComparison.Ordinal);
        Assert.Contains(result.Limits, limit => limit.Contains("XAML", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnAttachedPropertyNamedInXamlByItsBareNameIsProbablyUsed()
    {
        const string code = """
            using System.Windows;
            public static class Behave
            {
                public static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached("Shown", typeof(bool), typeof(Behave));
                public static bool GetShown(DependencyObject target) => (bool)target.GetValue(ShownProperty);
                public static void SetShown(DependencyObject target, bool value) => target.SetValue(ShownProperty, value);
            }
            static class Program { static void Main() {} }
            """;
        // A Setter whose style has no TargetType cannot be resolved; its Property names the attached property's whole family.
        var result = await new UnusedCodeFixture().Code(code)
            .Xaml("<Style xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Setter Property=\"Shown\" Value=\"True\" /></Style>").FindAsync();
        Assert.Contains("its member", result.Probably("Behave").Reason, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ tests, writes, projects

    [Fact]
    public async Task CodeOnlyTestsUseIsItsOwnGroupAndCannotBeRemoved()
    {
        var fixture = new UnusedCodeFixture()
            .Project("Lib").Project("Lib.Tests", references: "Lib")
            .Code("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Lib.Tests\")] namespace Lib; internal static class Pricing { internal static int Discount(int price) => price / 10; }", project: "Lib")
            .Code("namespace Lib.Tests; public class PricingTests { public void Discounts() => Lib.Pricing.Discount(100); }", project: "Lib.Tests");
        var result = await fixture.FindAsync(project: "Lib");
        var discount = result.Single("Pricing");
        Assert.Equal((UnusedCodeGroups.TestsOnly, "Only tests refer to it", false), (discount.Group, discount.Reason, discount.CanRemove));
        Assert.Equal("Code.cs", discount.Where);
        (await fixture.FindAsync(new(TestOnly: false), project: "Lib")).Lacks("Pricing", "Discount");
    }

    [Fact]
    public async Task HelpersOfATestProjectUsedByItsTestsAreUsed()
    {
        var result = await new UnusedCodeFixture().Project("Shop.Tests")
            .Code("[System.AttributeUsage(System.AttributeTargets.Method)] public sealed class FactAttribute : System.Attribute {} public class CartTests { [Fact] public void Totals() => Build(); static void Build() {} static void Spare() {} }", project: "Shop.Tests")
            .FindAsync();
        result.Lacks("Build");
        result.Unused("Spare");
    }

    [Fact]
    public async Task AFieldThatIsOnlyWrittenIsReported()
    {
        var result = await FindAsync("""
            class Counter
            {
                int _last;
                int _total;
                int Hidden { get; set; }
                public void Add(int value) { _last = value; _total += value; Hidden = value; }
                static void Main() => new Counter().Add(1);
            }
            """);
        var last = result.Single("_last");
        Assert.Equal((UnusedCodeGroups.Unused, "Only written, never read", false), (last.Group, last.Reason, last.CanRemove));
        Assert.Equal("Only written, never read", result.Single("Hidden").Reason);
        // A compound assignment reads the value.
        result.Lacks("_total");
    }

    [Fact]
    public async Task AWrittenFieldHoldingAnObjectIsOnlyProbablyUnused()
    {
        var result = await FindAsync("class Clock { System.Threading.Timer? _timer; public void Start() => _timer = new System.Threading.Timer(_ => { }); static void Main() => new Clock().Start(); }");
        Assert.Contains("kept alive", result.Probably("_timer").Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WrittenPublicFieldsAndPropertiesAreNotReported()
    {
        var result = await FindAsync("public class Options { public int Size; public string Name { get; set; } = \"\"; static void Main() { var options = new Options { Size = 1, Name = \"a\" }; } }");
        result.Lacks("Size", "Name");
    }

    [Fact]
    public async Task APublicTypeOfALibraryUsedByAnotherProjectIsUsed()
    {
        var result = await new UnusedCodeFixture()
            .Project("Lib").Project("App", OutputKind.ConsoleApplication, "Lib")
            .Code("namespace Lib; public class Formatter { public string Format(int value) => value.ToString(); public string Spare() => \"\"; }", project: "Lib")
            .Code("static class Program { static void Main() => System.Console.WriteLine(new Lib.Formatter().Format(1)); }", project: "App")
            .FindAsync(new(LibraryPublicMembers: true), project: "Lib");
        result.Lacks("Formatter", "Format");
        result.Unused("Spare");
    }

    [Fact]
    public async Task AProjectMissingAReferenceMakesWhatItCouldUseOnlyProbablyUnused()
    {
        // App cannot see the type it implements, so its call through that interface binds to nothing.
        var result = await new UnusedCodeFixture()
            .Project("Lib").Project("App", OutputKind.ConsoleApplication, "Lib").Project("Other", OutputKind.ConsoleApplication)
            .Code("namespace Lib; public class Store { public void Save() {} }", project: "Lib")
            .Code("class Host : Missing.IHost { public void Run() {} } static class Program { static void Main() {} }", project: "App")
            .Code("class Spare {} static class Program { static void Main() {} }", project: "Other")
            .FindAsync(new(LibraryPublicMembers: true));
        Assert.Contains("App does not compile completely (CS0246", result.Probably("Host").Reason, StringComparison.Ordinal);
        Assert.Contains("App does not compile completely", result.Probably("Store").Reason, StringComparison.Ordinal);
        result.Unused("Spare");
        Assert.Contains(result.Limits, limit => limit.StartsWith("App does not compile completely", StringComparison.Ordinal));
    }

    [Fact]
    public async Task APartialMethodWhoseGeneratedPartIsMissingIsKept()
    {
        var result = await FindAsync("partial class Shop { partial void OnTotalChanged(int value) {} void Spare() {} } static class Program { static void Main() => new Shop(); }");
        result.Lacks("OnTotalChanged");
        // Without the generated part the project does not compile, so nothing in it is called certainly unused.
        Assert.Contains("CS0759", result.Probably("Spare").Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InternalsUsedThroughInternalsVisibleToAreUsed()
    {
        var result = await new UnusedCodeFixture()
            .Project("Core").Project("App", OutputKind.ConsoleApplication, "Core")
            .Code("[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"App\")] namespace Core; internal static class Secrets { internal static string Key() => \"k\"; internal static string Spare() => \"\"; }", project: "Core")
            .Code("static class Program { static void Main() => System.Console.WriteLine(Core.Secrets.Key()); }", project: "App")
            .FindAsync(project: "Core");
        result.Lacks("Secrets", "Key");
        result.Unused("Spare");
    }

    [Fact]
    public async Task AProjectScopeListsOnlyThatProjectButCountsUsesEverywhere()
    {
        var fixture = new UnusedCodeFixture()
            .Project("Lib").Project("App", OutputKind.ConsoleApplication, "Lib")
            .Code("namespace Lib; internal class LibSpare {} public class Used {}", project: "Lib")
            .Code("class AppSpare {} static class Program { static void Main() => System.Console.WriteLine(new Lib.Used()); }", project: "App");
        var lib = await fixture.FindAsync(new(LibraryPublicMembers: true), project: "Lib");
        lib.Unused("LibSpare");
        lib.Lacks("AppSpare", "Used");
        var app = await fixture.FindAsync(project: "App");
        app.Unused("AppSpare");
        app.Lacks("LibSpare");
    }

    [Fact]
    public async Task AFileScopeListsOnlyThatFile()
    {
        var result = await new UnusedCodeFixture()
            .Code("class First {}", "First.cs").Code("class Second {} static class Program { static void Main() {} }", "Second.cs")
            .FindAsync(project: "App", file: "First.cs");
        result.Unused("First");
        result.Lacks("Second");
    }

    [Fact]
    public async Task ALinkedFileIsReportedOnce()
    {
        // The same path in two projects, as a linked file or a second target framework puts it.
        string shared = Path.Combine(UnusedCodeFixture.Root, "Shared", "Shared.cs");
        var result = await new UnusedCodeFixture().Project("A").Project("B").Code("class Shared { internal void Spare() {} }", shared, "A").Code("class Shared { internal void Spare() {} }", shared, "B")
            .FindAsync();
        Assert.Single(result.Findings, finding => finding.Name == "Shared");
    }

    [Fact]
    public async Task ASearchSentProjectByProjectFindsWhatTheWholeSearchFinds()
    {
        string shared = Path.Combine(UnusedCodeFixture.Root, "Shared", "Shared.cs");
        const string linked = "static class Shared { internal static void ForApp() {} internal static void ForTool() {} internal static void Spare() {} }";
        var fixture = new UnusedCodeFixture()
            .Project("Lib").Project("App", OutputKind.ConsoleApplication, "Lib").Project("Tool", OutputKind.ConsoleApplication)
            .Code("namespace Lib; public class Api { public void Open() {} public void Spare() {} }", project: "Lib")
            .Code("static class Program { static void Main() { new Lib.Api().Open(); Shared.ForApp(); } }", project: "App")
            .Code("static class Program { static void Main() => Shared.ForTool(); }", project: "Tool")
            .Code(linked, shared, "App").Code(linked, shared, "Tool");
        var settings = new UnusedCodeSettings(LibraryPublicMembers: true);
        var whole = await fixture.FindAsync(settings);
        var (session, solution) = fixture.Session(settings);
        // Asked one project at a time, in any order and side by side, as the shell asks.
        var parts = await Task.WhenAll(solution.Projects.Reverse().Select(project => session.FindAsync([project.Id], CancellationToken.None)));
        var together = parts.SelectMany(part => part.Findings).ToArray();

        Assert.Equal(whole.Findings.Select(finding => (finding.Key, finding.Group, finding.Reason)).Order(), together.Select(finding => (finding.Key, finding.Group, finding.Reason)).Order());
        // Each half of the linked file is used by one project: only the method neither uses is listed, once.
        Assert.Single(together, finding => finding.Name == "Spare" && finding.Container == "Shared");
        Assert.DoesNotContain(together, finding => finding.Name is "ForApp" or "ForTool");
        Assert.Single(together, finding => finding.Name == "Spare" && finding.Container == "Api");
    }

    [Fact]
    public async Task AProjectAskedAloneStillSeesTheOtherHalfOfALinkedFile()
    {
        string shared = Path.Combine(UnusedCodeFixture.Root, "Shared", "Shared.cs");
        const string linked = "static class Shared { internal static void ForApp() {} internal static void ForTool() {} }";
        var (session, solution) = new UnusedCodeFixture().Project("App", OutputKind.ConsoleApplication).Project("Tool", OutputKind.ConsoleApplication)
            .Code("static class Program { static void Main() => Shared.ForApp(); }", project: "App")
            .Code("static class Program { static void Main() => Shared.ForTool(); }", project: "Tool")
            .Code(linked, shared, "App").Code(linked, shared, "Tool").Session();
        var app = await session.FindAsync([solution.Projects.Single(project => project.Name == "App").Id], CancellationToken.None);
        Assert.Empty(app.Findings);
    }

    // ------------------------------------------------------------------ Toolkit

    private const string Toolkit = """
        namespace CommunityToolkit.Mvvm.ComponentModel { [System.AttributeUsage(System.AttributeTargets.Field)] public sealed class ObservablePropertyAttribute : System.Attribute {} }
        namespace CommunityToolkit.Mvvm.Input { [System.AttributeUsage(System.AttributeTargets.Method)] public sealed class RelayCommandAttribute : System.Attribute {} public sealed class RelayCommand(System.Action run) { public void Execute() => run(); } }
        """;

    [Fact]
    public async Task AToolkitMemberIsUsedWhenWhatIsGeneratedFromItIs()
    {
        var result = await new UnusedCodeFixture()
            .Code(Toolkit, "Toolkit.cs")
            .Code("""
                using CommunityToolkit.Mvvm.ComponentModel;
                using CommunityToolkit.Mvvm.Input;
                partial class ShopViewModel
                {
                    [ObservableProperty] private string _title = "";
                    [ObservableProperty] private int _spareCount;
                    [RelayCommand] private void Save() {}
                    [RelayCommand] private void Discard() {}
                    static void Main() { var model = new ShopViewModel(); System.Console.WriteLine(model.Title); model.SaveCommand.Execute(); }
                }
                """)
            .Code("""
                partial class ShopViewModel
                {
                    public string Title { get => _title; set => _title = value; }
                    public int SpareCount { get => _spareCount; set => _spareCount = value; }
                    public CommunityToolkit.Mvvm.Input.RelayCommand SaveCommand => new(Save);
                    public CommunityToolkit.Mvvm.Input.RelayCommand DiscardCommand => new(Discard);
                }
                """, "ShopViewModel.g.cs")
            .FindAsync();
        // What the generator wrote refers to every one of them; that is not a use.
        result.Lacks("_title", "Save");
        result.Unused("_spareCount");
        result.Unused("Discard");
    }

    [Fact]
    public async Task AToolkitMemberWithoutGeneratedCodeIsNotJudged()
    {
        var result = await new UnusedCodeFixture().Code(Toolkit, "Toolkit.cs")
            .Code("using CommunityToolkit.Mvvm.Input; partial class Model { [RelayCommand] private void Run() {} static void Main() => System.Console.WriteLine(new Model()); }")
            .FindAsync();
        result.Lacks("Run");
    }

    // ------------------------------------------------------------------ the fast path, limits and cancellation

    [Fact]
    public async Task TheTokenPassAgreesWithAReferenceSearchPerDeclaration()
    {
        var fixture = new UnusedCodeFixture()
            .Project("Lib").Project("App", OutputKind.ConsoleApplication, "Lib")
            .Code("""
                namespace Lib;
                using System;
                public class Catalog
                {
                    public int Count => Items.Length;
                    internal string[] Items = [];
                    internal void Clear() => Items = [];
                    internal int Find(string name) => Array.IndexOf(Items, name);
                    internal int Find(int index) => index;
                    private static void Unused() {}
                    public event EventHandler? Changed;
                    internal void Raise() => Changed?.Invoke(this, EventArgs.Empty);
                }
                internal class Orphan { internal void Walk() => Walk(); }
                public static class Ext { public static int Twice(this int value) => value * 2; public static int Thrice(this int value) => value * 3; }
                """, project: "Lib")
            .Code("""
                using System;
                using Lib;
                class Program
                {
                    static void Main() { var catalog = new Lib.Catalog(); Console.WriteLine(catalog.Count + 2.Twice()); Shown(); }
                    static void Shown() {}
                    static void Hidden() {}
                    int _value;
                    int Value => _value;
                }
                """, project: "App");
        var solution = fixture.Build();
        var fast = (await fixture.FindAsync(new(LibraryPublicMembers: true), solution: solution)).Findings
            .Where(finding => finding.Group == UnusedCodeGroups.Unused).Select(finding => finding.Container + "." + finding.Display).Order().ToArray();

        var slow = new List<string>();
        var reportedTypes = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        var declared = new List<ISymbol>();
        foreach (var project in solution.Projects)
        {
            var compilation = (await project.GetCompilationAsync())!;
            foreach (var tree in compilation.SyntaxTrees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var node in (await tree.GetRootAsync()).DescendantNodes())
                    if (model.GetDeclaredSymbol(node) is { } symbol && symbol is INamedTypeSymbol or IMethodSymbol or IPropertySymbol or IFieldSymbol or IEventSymbol
                        && UnusedCodeRules.Judge(symbol, checkPublic: true, enumMembers: false) == UnusedCodeRules.Verdict.Check)
                        declared.Add(symbol);
            }
        }
        foreach (var symbol in declared.OrderBy(symbol => symbol is INamedTypeSymbol ? 0 : 1))
        {
            if (symbol.ContainingType is { } owner && reportedTypes.Contains(owner)) continue;
            var own = symbol.DeclaringSyntaxReferences.Select(reference => (reference.SyntaxTree, Span: reference.GetSyntax().Span)).ToArray();
            var references = (await SymbolFinder.FindReferencesAsync(symbol, solution)).SelectMany(found => found.Locations)
                .Where(location => !own.Any(self => self.SyntaxTree == location.Location.SourceTree && self.Span.Contains(location.Location.SourceSpan)));
            // Uses of a member from outside its type are uses of the type, as for an extension class.
            if (symbol is INamedTypeSymbol type && !references.Any())
                foreach (var member in type.GetMembers())
                    references = references.Concat((await SymbolFinder.FindReferencesAsync(member, solution)).SelectMany(found => found.Locations)
                        .Where(location => !own.Any(self => self.SyntaxTree == location.Location.SourceTree && self.Span.Contains(location.Location.SourceSpan))));
            if (references.Any()) continue;
            if (symbol is INamedTypeSymbol reported) reportedTypes.Add(reported);
            slow.Add((symbol.ContainingType?.Name ?? symbol.ContainingNamespace.ToDisplayString()) + "." + (symbol is IMethodSymbol or INamedTypeSymbol
                ? symbol.ToDisplayString(new SymbolDisplayFormat(memberOptions: SymbolDisplayMemberOptions.IncludeParameters, parameterOptions: SymbolDisplayParameterOptions.IncludeType,
                    miscellaneousOptions: SymbolDisplayMiscellaneousOptions.UseSpecialTypes)) : symbol.Name));
        }
        Assert.Equal(slow.Order().ToArray(), fast);
        Assert.Contains("Catalog.Find(int)", fast);
        Assert.Contains("Lib.Orphan", fast);
        Assert.Contains("Ext.Thrice(int)", fast);
    }

    [Fact]
    public async Task TheListStopsAtTheMaximum()
    {
        var result = await new UnusedCodeFixture().Code("class A {} class B {} class C {} static class Program { static void Main() {} }").FindAsync(maximum: 2);
        Assert.True(result.Truncated);
        Assert.Equal(2, result.Findings.Count);
        Assert.Equal(3, result.Candidates);
    }

    [Fact]
    public async Task ARunCanBeCancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new UnusedCodeFixture().Code("class A {}").FindAsync(token: cancel.Token));
    }

    [Fact]
    public async Task AnEmptyScopeFindsNothing()
    {
        var result = await new UnusedCodeFixture().Code("static class Program { static void Main() {} }").FindAsync();
        Assert.Empty(result.Findings);
        Assert.Equal(0, result.Candidates);
    }
}
