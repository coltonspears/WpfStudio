using System.Xml.Linq;
using WpfStudio.Core.Wpf;
using WpfStudio.Core.Wpf.XamlToolbox;

namespace WpfStudio.Core.Tests;

/// <summary>The templates New WPF item gained with Insert control. Text only: nothing here needs Windows or a WPF build.</summary>
public sealed class XamlToolboxScaffoldTests
{
    [Fact]
    public void NewTemplatesAreWellFormedAndFollowTheUserControlConventions()
    {
        foreach (var xaml in new[] { ScaffoldTemplates.WindowXaml("Shop.Views", "MainWindow"), ScaffoldTemplates.PageXaml("Shop.Views", "Start"), ScaffoldTemplates.GenericDictionary("Shop.Controls", "Gauge") })
            XDocument.Parse(xaml);
        Assert.StartsWith("<Window x:Class=\"Shop.Views.MainWindow\"", ScaffoldTemplates.WindowXaml("Shop.Views", "MainWindow"), StringComparison.Ordinal);
        Assert.Contains("public partial class MainWindow : Window\n{\n    public MainWindow() => InitializeComponent();", ScaffoldTemplates.WindowCode("Shop.Views", "MainWindow"), StringComparison.Ordinal);
        Assert.Contains("public partial class Start : Page", ScaffoldTemplates.PageCode("Shop.Views", "Start"), StringComparison.Ordinal);
        Assert.Contains("DefaultStyleKeyProperty.OverrideMetadata(typeof(Gauge), new FrameworkPropertyMetadata(typeof(Gauge)))", ScaffoldTemplates.CustomControl("Shop.Controls", "Gauge"), StringComparison.Ordinal);
        Assert.Contains("<Style TargetType=\"{x:Type local:Gauge}\">", ScaffoldTemplates.GenericDictionary("Shop.Controls", "Gauge"), StringComparison.Ordinal);
        Assert.Contains("[ValueConversion(typeof(object), typeof(object))]\npublic sealed class Flag : IValueConverter", ScaffoldTemplates.Converter("Shop", "Flag"), StringComparison.Ordinal);
        Assert.Contains("DependencyProperty.RegisterAttached(\"IsEnabled\", typeof(bool), typeof(Focus)", ScaffoldTemplates.AttachedProperty("Shop", "Focus"), StringComparison.Ordinal);
        Assert.Contains("public sealed class Drag : Behavior<FrameworkElement>", ScaffoldTemplates.Behavior("Shop", "Drag"), StringComparison.Ordinal);
        Assert.Contains("using Microsoft.Xaml.Behaviors;", ScaffoldTemplates.Behavior("Shop", "Drag"), StringComparison.Ordinal);
        var annotated = ScaffoldTemplates.PlainViewModel("Shop", "CartViewModel", nullable: true);
        Assert.Contains("public class CartViewModel : INotifyPropertyChanged", annotated, StringComparison.Ordinal);
        Assert.Contains("public event PropertyChangedEventHandler? PropertyChanged;", annotated, StringComparison.Ordinal);
        Assert.DoesNotContain("?", ScaffoldTemplates.PlainViewModel("Shop", "CartViewModel", nullable: false).Replace("PropertyChanged?.Invoke", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void TheStyleIsMergedIntoAnExistingGenericDictionaryWithItsPrefix()
    {
        const string generic = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\r\n                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\r\n                    xmlns:local=\"clr-namespace:Shop\">\r\n    <Style TargetType=\"{x:Type local:Dial}\" />\r\n</ResourceDictionary>\r\n";
        var merged = ScaffoldingService.MergeGenericStyle(generic, "Shop.Controls", "Gauge")!;
        Assert.Contains("                    xmlns:local=\"clr-namespace:Shop\"\r\n                    xmlns:controls=\"clr-namespace:Shop.Controls\">", merged, StringComparison.Ordinal);
        Assert.Contains("    <Style TargetType=\"{x:Type local:Dial}\" />\r\n    <Style TargetType=\"{x:Type controls:Gauge}\">\r\n", merged, StringComparison.Ordinal);
        Assert.EndsWith("    </Style>\r\n</ResourceDictionary>\r\n", merged, StringComparison.Ordinal);
        Assert.DoesNotContain("\r\r", merged, StringComparison.Ordinal);
        Assert.Equal(merged.Split("\r\n").Length - 1, merged.Split('\n').Length - 1);
        XDocument.Parse(merged);
        Assert.Throws<InvalidOperationException>(() => ScaffoldingService.MergeGenericStyle(merged, "Shop.Controls", "Gauge"));
        Assert.Null(ScaffoldingService.MergeGenericStyle("<!-- empty -->", "Shop", "Gauge"));
    }

    [Fact]
    public void AThemeInfoThatLooksNowhereIsSwitchedToTheAssembly()
    {
        const string source = "using System.Windows;\n\n[assembly: ThemeInfo(\n    ResourceDictionaryLocation.None,\n    ResourceDictionaryLocation.None\n)]\n";
        Assert.Equal(source.Replace("    ResourceDictionaryLocation.None\n)", "    ResourceDictionaryLocation.SourceAssembly\n)", StringComparison.Ordinal), ScaffoldingService.EnableGenericThemes(source));
        Assert.Null(ScaffoldingService.EnableGenericThemes("[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]"));
        Assert.Null(ScaffoldingService.EnableGenericThemes("class Nothing { }"));
    }

    // The AssemblyInfo.cs of the WPF project template, as in src/WpfStudio.App/AssemblyInfo.cs.
    private const string TemplateAssemblyInfo = """
        using System.Windows;

        [assembly:ThemeInfo(
            ResourceDictionaryLocation.None,            //where theme specific resource dictionaries are located
                                                        //(used if a resource is not found in the page,
                                                        // or application resource dictionaries)
            ResourceDictionaryLocation.SourceAssembly   //where the generic resource dictionary is located
                                                        //(used if a resource is not found in the page,
                                                        // app, or any theme specific resource dictionaries)
        )]
        """;

    [Fact]
    public void TheTemplateThemeInfoWithItsCommentsIsRecognized()
    {
        Assert.True(ScaffoldingService.DeclaresThemeInfo(TemplateAssemblyInfo));
        Assert.Null(ScaffoldingService.EnableGenericThemes(TemplateAssemblyInfo));

        var off = TemplateAssemblyInfo.Replace("ResourceDictionaryLocation.SourceAssembly   //where the generic", "ResourceDictionaryLocation.None   //where the generic", StringComparison.Ordinal);
        Assert.Equal(TemplateAssemblyInfo, ScaffoldingService.EnableGenericThemes(off));
    }

    [Theory]
    [InlineData("[assembly : ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]")]
    [InlineData("[ assembly: /* themes */ ThemeInfoAttribute( /* a */ ResourceDictionaryLocation.None /* b */ , /* c */ ResourceDictionaryLocation.SourceAssembly /* d */ )]")]
    [InlineData("[assembly: System.Windows.ThemeInfo(System.Windows.ResourceDictionaryLocation.None, System.Windows.ResourceDictionaryLocation.SourceAssembly)]")]
    [InlineData("[assembly: global::System.Windows.ThemeInfoAttribute(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]")]
    [InlineData("[assembly: SupportedOSPlatform(\"windows\"), ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]")]
    [InlineData("[assembly: ThemeInfo(themeDictionaryLocation: ResourceDictionaryLocation.None, genericDictionaryLocation: ResourceDictionaryLocation.SourceAssembly)]")]
    public void AnyAssemblyThemeInfoCountsAsDeclared(string source) => Assert.True(ScaffoldingService.DeclaresThemeInfo(source));

    [Theory]
    [InlineData("// [assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]")]
    [InlineData("/* [assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)] */")]
    [InlineData("[assembly: MyThemeInfo(1, 2)]")]
    [InlineData("[ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)] class Odd { }")]
    public void CommentsAndOtherAttributesDoNotCountAsDeclared(string source) => Assert.False(ScaffoldingService.DeclaresThemeInfo(source));

    [Fact]
    public void OnlyTheGenericLocationWordChangesAndCommentsStay()
    {
        const string source = "[assembly: ThemeInfo(ResourceDictionaryLocation.None /* themes */, /* generic */ ResourceDictionaryLocation . None // nowhere\n)]";
        Assert.Equal("[assembly: ThemeInfo(ResourceDictionaryLocation.None /* themes */, /* generic */ ResourceDictionaryLocation . SourceAssembly // nowhere\n)]",
            ScaffoldingService.EnableGenericThemes(source));
    }

    [Fact]
    public async Task ACustomControlAddsNoSecondThemeInfoToTheTemplateAssemblyInfo()
    {
        var directory = NewDirectory();
        try
        {
            var project = Path.Combine(directory, "Shop.csproj");
            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            await File.WriteAllTextAsync(Path.Combine(directory, "AssemblyInfo.cs"), TemplateAssemblyInfo);
            var created = await new ScaffoldingService().CreateAsync(project, directory, "Gauge", ScaffoldKind.CustomControl);
            Assert.DoesNotContain(created, change => change.Path.EndsWith("ThemeInfo.cs", StringComparison.Ordinal));
            Assert.DoesNotContain(created, change => change.Path.EndsWith("AssemblyInfo.cs", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void ChoicesListEachNewTemplateAfterItsClosestKindAndExplainAMissingPackage()
    {
        var kinds = XamlToolboxScaffoldChoices.For(true).Select(choice => choice.Kind).ToArray();
        Assert.Equal([ScaffoldKind.ViewAndViewModel, ScaffoldKind.ViewAndPlainViewModel, ScaffoldKind.UserControl, ScaffoldKind.Window, ScaffoldKind.Page, ScaffoldKind.CustomControl,
            ScaffoldKind.ViewModel, ScaffoldKind.ResourceDictionary, ScaffoldKind.Converter, ScaffoldKind.AttachedProperty, ScaffoldKind.Behavior], kinds);
        Assert.All(XamlToolboxScaffoldChoices.For(true), choice => Assert.True(choice.IsAvailable));
        Assert.All(XamlToolboxScaffoldChoices.For(null), choice => Assert.True(choice.IsAvailable));
        var behavior = XamlToolboxScaffoldChoices.For(false).Single(choice => !choice.IsAvailable);
        Assert.Equal(ScaffoldKind.Behavior, behavior.Kind);
        Assert.Contains("Microsoft.Xaml.Behaviors.Wpf", behavior.Note, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACustomControlCreatesOrMergesItsThemeAndTurnsOnThemeInfo()
    {
        var directory = NewDirectory();
        try
        {
            var project = Path.Combine(directory, "Shop.csproj");
            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            var controls = Directory.CreateDirectory(Path.Combine(directory, "Controls")).FullName;
            Directory.CreateDirectory(Path.Combine(directory, "obj"));
            await File.WriteAllTextAsync(Path.Combine(directory, "obj", "Stale.cs"), "[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]");

            var created = await new ScaffoldingService().CreateAsync(project, controls, "Gauge", ScaffoldKind.CustomControl);
            Assert.Equal(["Gauge.cs", "Generic.xaml", "ThemeInfo.cs"], created.Select(change => Path.GetFileName(change.Path)).Order(StringComparer.Ordinal));
            Assert.All(created, change => Assert.Empty(change.Before));
            Assert.Contains("namespace Shop.Controls;", created.Single(change => change.Path.EndsWith("Gauge.cs", StringComparison.Ordinal)).After, StringComparison.Ordinal);
            Assert.Equal(Path.Combine(directory, "Themes", "Generic.xaml"), created.Single(change => change.Path.EndsWith("Generic.xaml", StringComparison.Ordinal)).Path);
            Assert.Contains("xmlns:local=\"clr-namespace:Shop.Controls\"", created.Single(change => change.Path.EndsWith("Generic.xaml", StringComparison.Ordinal)).After, StringComparison.Ordinal);

            Directory.CreateDirectory(Path.Combine(directory, "Themes"));
            const string generic = "<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n</ResourceDictionary>\n";
            await File.WriteAllTextAsync(Path.Combine(directory, "Themes", "Generic.xaml"), generic);
            const string assemblyInfo = "using System.Windows;\n[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.None)]\n";
            await File.WriteAllTextAsync(Path.Combine(directory, "AssemblyInfo.cs"), assemblyInfo);
            var merged = await new ScaffoldingService().CreateAsync(project, controls, "Dial", ScaffoldKind.CustomControl);
            var theme = merged.Single(change => change.Path.EndsWith("Generic.xaml", StringComparison.Ordinal));
            Assert.Equal(generic, theme.Before);
            Assert.Contains("<Style TargetType=\"{x:Type controls:Dial}\">", theme.After, StringComparison.Ordinal);
            var info = merged.Single(change => change.Path.EndsWith("AssemblyInfo.cs", StringComparison.Ordinal));
            Assert.Equal(assemblyInfo.Replace("None)]", "SourceAssembly)]", StringComparison.Ordinal), info.After);
            Assert.DoesNotContain(merged, change => change.Path.EndsWith("ThemeInfo.cs", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task ABehaviorNeedsItsPackageAndNamesAreCheckedBeforeAnythingIsWritten()
    {
        var directory = NewDirectory();
        try
        {
            var project = Path.Combine(directory, "Shop.csproj");
            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework><Nullable>enable</Nullable></PropertyGroup></Project>");
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => new ScaffoldingService().CreateAsync(project, directory, "DragBehavior", ScaffoldKind.Behavior));
            Assert.Equal(ScaffoldingService.BehaviorsMissing, refused.Message);

            var plain = await new ScaffoldingService().CreateAsync(project, directory, "Cart", ScaffoldKind.ViewAndPlainViewModel);
            Assert.Equal(["Cart.xaml", "Cart.xaml.cs", "CartViewModel.cs"], plain.Select(change => Path.GetFileName(change.Path)).Order(StringComparer.Ordinal));
            Assert.Contains("PropertyChangedEventHandler? PropertyChanged", plain.Single(change => change.Path.EndsWith("CartViewModel.cs", StringComparison.Ordinal)).After, StringComparison.Ordinal);
            Assert.DoesNotContain(plain, change => change.Path == project);

            await File.WriteAllTextAsync(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PackageReference Include=\"microsoft.xaml.behaviors.wpf\" Version=\"1.1.135\" /></ItemGroup></Project>");
            var behavior = Assert.Single(await new ScaffoldingService().CreateAsync(project, directory, "DragBehavior", ScaffoldKind.Behavior));
            Assert.Contains("public sealed class DragBehavior : Behavior<FrameworkElement>", behavior.After, StringComparison.Ordinal);

            await File.WriteAllTextAsync(Path.Combine(directory, "Main.xaml"), "<Window />");
            await Assert.ThrowsAsync<IOException>(() => new ScaffoldingService().CreateAsync(project, directory, "Main", ScaffoldKind.Window));
            await Assert.ThrowsAsync<ArgumentException>(() => new ScaffoldingService().CreateAsync(project, directory, "class", ScaffoldKind.Page));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static string NewDirectory() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "WpfStudioTests", Guid.NewGuid().ToString("N"))).FullName;
}
