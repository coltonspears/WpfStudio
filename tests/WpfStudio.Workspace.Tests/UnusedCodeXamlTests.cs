using WpfStudio.Contracts;

namespace WpfStudio.Workspace.Tests;

/// <summary>Find unused code and XAML: each kind of XAML use keeps a declaration, and a name XAML cannot tie moves it to probably unused.</summary>
public sealed class UnusedCodeXamlTests
{
    private const string Namespaces = "xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' " +
        "xmlns:d='http://schemas.microsoft.com/expression/blend/2008' xmlns:local='clr-namespace:Shop'";

    private const string Main = "namespace Shop; static class Program { static void Main() {} }";

    private static Task<UnusedCodeAnalysis> FindAsync(string code, string xaml) =>
        new UnusedCodeFixture().Code(Main, "Program.cs").Code(code).Xaml(xaml).FindAsync();

    private static string Window(string body, string attributes = "") => $"<Window {Namespaces} {attributes}>{body}</Window>";

    [Fact]
    public async Task AnElementKeepsItsType()
    {
        var result = await FindAsync("namespace Shop; class Gauge : System.Windows.Controls.Control {} class Spare : System.Windows.Controls.Control {}",
            Window("<local:Gauge/>"));
        result.Lacks("Gauge");
        result.Unused("Spare");
    }

    [Fact]
    public async Task AnAttachedPropertyKeepsItsOwnerFieldAndAccessors()
    {
        var result = await FindAsync("""
            namespace Shop;
            using System.Windows;
            static class Layout
            {
                public static readonly DependencyProperty SideProperty = DependencyProperty.RegisterAttached("Side", typeof(int), typeof(Layout));
                public static int GetSide(DependencyObject target) => (int)target.GetValue(SideProperty);
                public static void SetSide(DependencyObject target, int value) => target.SetValue(SideProperty, value);
            }
            """, Window("<Grid local:Layout.Side='2'/>"));
        result.Lacks("Layout", "SideProperty", "GetSide", "SetSide");
    }

    [Fact]
    public async Task APropertyElementKeepsItsOwnerAndProperty()
    {
        var result = await FindAsync("""
            namespace Shop;
            using System.Windows;
            static class Hints
            {
                public static readonly DependencyProperty TipProperty = DependencyProperty.RegisterAttached("Tip", typeof(object), typeof(Hints));
                public static object GetTip(DependencyObject target) => target.GetValue(TipProperty);
                public static void SetTip(DependencyObject target, object value) => target.SetValue(TipProperty, value);
            }
            """, Window("<Grid><local:Hints.Tip><TextBlock/></local:Hints.Tip></Grid>"));
        result.Lacks("Hints", "TipProperty", "GetTip", "SetTip");
    }

    [Fact]
    public async Task XClassKeepsTheCodeBehindType()
    {
        var result = await FindAsync("namespace Shop; partial class MainWindow : System.Windows.Window {} class Other {}",
            Window("", "x:Class='Shop.MainWindow'"));
        result.Lacks("MainWindow");
        result.Unused("Other");
    }

    [Fact]
    public async Task AnEventHandlerNamedInXamlIsUsed()
    {
        var result = await FindAsync("""
            namespace Shop;
            using System.Windows;
            partial class MainWindow : Window
            {
                void OnSave(object sender, RoutedEventArgs e) {}
                void OnSpare(object sender, RoutedEventArgs e) {}
            }
            """, Window("<Button Click='OnSave'/>", "x:Class='Shop.MainWindow'"));
        result.Lacks("OnSave");
        result.Unused("OnSpare");
    }

    [Fact]
    public async Task ABindingResolvedThroughItsDataContextKeepsTheProperty()
    {
        var result = await FindAsync("""
            namespace Shop;
            public class CartViewModel { public string Title { get; set; } = ""; public int Spare { get; set; } }
            """, Window("<TextBlock Text='{Binding Title}'/>", "d:DataContext='{d:DesignInstance local:CartViewModel}'"));
        result.Lacks("Title", "CartViewModel");
        result.Unused("Spare");
    }

    [Fact]
    public async Task ABindingWithAnUnknownSourceMakesAPropertyProbablyUsed()
    {
        var result = await new UnusedCodeFixture()
            .Code("namespace Shop; static class Program { static void Main() => System.Console.WriteLine(new Customer()); }", "Program.cs")
            .Code("namespace Shop; public class Customer { public string Nickname { get; set; } = \"\"; public string Spare { get; set; } = \"\"; }")
            .Xaml(Window("<StackPanel>\n<TextBlock Text='{Binding Nickname}'/>\n</StackPanel>"))
            .FindAsync();
        var nickname = result.Probably("Nickname");
        Assert.Contains("XAML", nickname.Reason, StringComparison.Ordinal);
        Assert.Equal("View.xaml line 2", nickname.Where);
        result.Unused("Spare");
    }

    [Fact]
    public async Task AnUnusedTypeWithAMemberNamedInXamlIsProbablyUsed()
    {
        var result = await FindAsync("namespace Shop; public class Customer { public string Nickname { get; set; } = \"\"; }",
            Window("<TextBlock Text='{Binding Nickname}'/>"));
        Assert.Contains("its member Nickname", result.Probably("Customer").Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task XStaticKeepsTheTypeAndTheMember()
    {
        var result = await FindAsync("namespace Shop; static class Defaults { public static double Width = 10; public static double Height = 20; }",
            Window("<Border Width='{x:Static local:Defaults.Width}'/>"));
        result.Lacks("Defaults", "Width");
        result.Unused("Height");
    }

    [Fact]
    public async Task XTypeAndDataTypeKeepTypes()
    {
        var result = await FindAsync("namespace Shop; public class Order {} public class Invoice {} public class Receipt {}",
            Window("<Window.Resources><DataTemplate DataType='{x:Type local:Order}'/><DataTemplate DataType='local:Invoice'/></Window.Resources>"));
        result.Lacks("Order", "Invoice");
        result.Unused("Receipt");
    }

    [Fact]
    public async Task AConverterDeclaredAsAResourceIsUsed()
    {
        var result = await FindAsync("""
            namespace Shop;
            using System;
            using System.Globalization;
            using System.Windows.Data;
            public class YesNoConverter : IValueConverter
            {
                public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value;
                public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value;
            }
            public class SpareConverter : IValueConverter
            {
                public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value;
                public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value;
            }
            """, Window("<Window.Resources><local:YesNoConverter x:Key='YesNo'/></Window.Resources>"));
        result.Lacks("YesNoConverter", "Convert", "ConvertBack");
        result.Unused("SpareConverter");
    }

    [Fact]
    public async Task ASetterKeepsTheDependencyPropertyOfTheStyleTarget()
    {
        var result = await FindAsync("""
            namespace Shop;
            using System.Windows;
            using System.Windows.Controls;
            public class Meter : Control
            {
                public static readonly DependencyProperty LevelProperty = DependencyProperty.Register("Level", typeof(double), typeof(Meter));
                public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
            }
            """, Window("<Window.Resources><Style TargetType='local:Meter'><Setter Property='Level' Value='1'/></Style></Window.Resources>"));
        result.Lacks("LevelProperty", "Level", "Meter");
    }

    [Fact]
    public async Task APropertySetOnACustomElementIsUsed()
    {
        var result = await FindAsync("namespace Shop; public class Card : System.Windows.Controls.ContentControl { public string Caption { get; set; } = \"\"; public string Footer { get; set; } = \"\"; }",
            Window("<local:Card Caption='Total'/>"));
        result.Lacks("Card", "Caption");
        result.Unused("Footer");
    }

    [Fact]
    public async Task ADataGridThatMakesItsOwnColumnsMakesPublicPropertiesProbablyUsed()
    {
        static Task<UnusedCodeAnalysis> FindWith(string grid) => new UnusedCodeFixture()
            .Code("namespace Shop; static class Program { static void Main() => System.Console.WriteLine(new Row()); }", "Program.cs")
            .Code("namespace Shop; public class Row { public string Name { get; set; } = \"\"; }")
            .Xaml(Window(grid)).FindAsync();
        var automatic = (await FindWith("<DataGrid/>")).Probably("Name");
        Assert.Contains("DataGrid", automatic.Reason, StringComparison.Ordinal);
        Assert.Equal("View.xaml line 1", automatic.Where);
        (await FindWith("<DataGrid AutoGenerateColumns='False'/>")).Unused("Name");
    }

    [Fact]
    public async Task AGeneratedCommandBoundInXamlKeepsItsMethod()
    {
        var result = await new UnusedCodeFixture().Code(Main, "Program.cs")
            .Code("namespace CommunityToolkit.Mvvm.Input { [System.AttributeUsage(System.AttributeTargets.Method)] public sealed class RelayCommandAttribute : System.Attribute {} }", "Toolkit.cs")
            .Code("""
                namespace Shop;
                using CommunityToolkit.Mvvm.Input;
                public partial class CartViewModel { [RelayCommand] private void Checkout() {} [RelayCommand] private void Clear() {} [RelayCommand] private void Spare() {} }
                """)
            .Code("""
                namespace Shop;
                public partial class CartViewModel
                {
                    public System.Windows.Input.ICommand CheckoutCommand => null!;
                    public System.Windows.Input.ICommand ClearCommand => null!;
                    public System.Windows.Input.ICommand SpareCommand => null!;
                    void Wire() { Checkout(); Clear(); Spare(); }
                }
                """, "CartViewModel.g.cs")
            .Xaml(Window("<StackPanel><Button Command='{Binding CheckoutCommand}'/><Button Command='{Binding ClearCommand}' DataContext='{Binding Other}'/></StackPanel>",
                "d:DataContext='{d:DesignInstance local:CartViewModel}'"))
            .FindAsync();
        result.Lacks("Checkout");
        // Bound where the source is not known, the generated name can be tied to nothing: probably used.
        Assert.Equal(UnusedCodeGroups.Probably, result.Single("Clear").Group);
        result.Unused("Spare");
    }

    [Fact]
    public async Task XamlInAnotherProjectKeepsALibraryType()
    {
        var result = await new UnusedCodeFixture()
            .Project("Controls").Project("App", Microsoft.CodeAnalysis.OutputKind.ConsoleApplication, "Controls")
            .Code("namespace Controls; public class Ring : System.Windows.Controls.Control {} public class Spare {}", project: "Controls")
            .Code(Main, "Program.cs")
            .Xaml("<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:c='clr-namespace:Controls;assembly=Controls'><c:Ring/></Window>")
            .FindAsync(new(LibraryPublicMembers: true), project: "Controls");
        result.Lacks("Ring");
        result.Unused("Spare");
    }

    [Fact]
    public async Task ANameOnlyInAXamlCommentIsProbablyUsed()
    {
        var result = await FindAsync("namespace Shop; class Legacy {}", Window("<!-- Legacy view kept for reference -->"));
        Assert.Equal("View.xaml line 1", result.Probably("Legacy").Where);
    }
}
