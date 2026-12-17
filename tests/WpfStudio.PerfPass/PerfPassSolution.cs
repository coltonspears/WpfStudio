using System.Globalization;
using System.Text;

namespace WpfStudio.PerfPass;

/// <summary>
/// Writes a large synthetic WPF solution: one core library, 14 class libraries, 24 WPF libraries with 25 views each and one WPF
/// application, 40 projects, about 4,000 C# files and 600 views with code-behind, resource dictionaries, project references in
/// layers, and a few very large files. Every name the measurements look for is fixed, so two runs measure the same requests.
/// </summary>
internal static class PerfPassSolution
{
    public const int DomainCount = 14, UiCount = 24, ViewsPerUi = 25, ModelCount = 100, ServicesPerDomain = 100, HelpersPerUi = 50, AppFiles = 40;
    public const int LargeMethods = 1_000;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Write(string root)
    {
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
            throw new InvalidOperationException($"{root} is not empty; the generator writes only into a new folder.");
        Directory.CreateDirectory(root);
        var projects = new List<string>();
        File.WriteAllText(Path.Combine(root, "Directory.Build.props"),
            "<Project><PropertyGroup><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><EnableWindowsTargeting>true</EnableWindowsTargeting>" +
            "<TreatWarningsAsErrors>false</TreatWarningsAsErrors></PropertyGroup></Project>\n");

        projects.Add(WriteCore(root));
        for (int d = 0; d < DomainCount; d++) projects.Add(WriteDomain(root, d));
        for (int u = 0; u < UiCount; u++) projects.Add(WriteUi(root, u));
        projects.Add(WriteApp(root));

        var solution = new StringBuilder("<Solution>\n");
        foreach (var project in projects) solution.Append("  <Project Path=\"").Append(Path.GetRelativePath(root, project).Replace('\\', '/')).Append("\" />\n");
        solution.Append("</Solution>\n");
        var path = Path.Combine(root, "PerfPass.slnx");
        File.WriteAllText(path, solution.ToString());
        return path;
    }

    private static string Project(string root, string name, string sdkBody)
    {
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".csproj");
        File.WriteAllText(path, "<Project Sdk=\"Microsoft.NET.Sdk\">\n" + sdkBody + "</Project>\n");
        return path;
    }

    private static string References(params string[] names) =>
        "  <ItemGroup>\n" + string.Concat(names.Select(name => $"    <ProjectReference Include=\"..\\{name}\\{name}.csproj\" />\n")) + "  </ItemGroup>\n";

    private static void Write(string root, string project, string relative, string text)
    {
        var path = Path.Combine(root, project, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string WriteCore(string root)
    {
        const string name = "Shared.Core";
        var path = Project(root, name, "  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>\n");
        Write(root, name, "EntityBase.cs", """
            using System.ComponentModel;
            using System.Runtime.CompilerServices;

            namespace Shared.Core;

            /// <summary>Every model has an identity and a name that the views show.</summary>
            public abstract class EntityBase : INotifyPropertyChanged
            {
                private string _name = "";
                public int Id { get; set; }
                public string Name { get => _name; set { if (_name == value) return; _name = value; Raise(); } }
                public DateTime Created { get; init; } = DateTime.UtcNow;
                public event PropertyChangedEventHandler? PropertyChanged;
                protected void Raise([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
                public override string ToString() => $"{GetType().Name} {Id}: {Name}";
            }

            public interface IRepository<T> where T : EntityBase
            {
                T? Find(int id);
                IReadOnlyList<T> All();
                void Save(T item);
                event EventHandler<T>? Saved;
            }

            public sealed class MemoryRepository<T> : IRepository<T> where T : EntityBase
            {
                private readonly Dictionary<int, T> _items = [];
                public event EventHandler<T>? Saved;
                public T? Find(int id) => _items.GetValueOrDefault(id);
                public IReadOnlyList<T> All() => [.. _items.Values.OrderBy(item => item.Name, StringComparer.Ordinal)];
                public void Save(T item) { _items[item.Id] = item; Saved?.Invoke(this, item); }
            }
            """);
        for (int m = 0; m < ModelCount; m++)
        {
            var other = Model((m + ModelCount - 1) % ModelCount);
            Write(root, name, $"Models/{Model(m)}.cs", $$"""
                namespace Shared.Core.Models;

                /// <summary>Synthetic model {{m}}.</summary>
                public sealed class {{Model(m)}} : EntityBase
                {
                    public decimal Amount { get; set; }
                    public int Quantity { get; set; }
                    public string Description { get; set; } = "";
                    public List<string> Tags { get; } = [];
                    public {{other}}? Previous { get; set; }

                    public decimal Total() => Amount * Quantity;

                    public bool Matches(string query) =>
                        Name.Contains(query, StringComparison.OrdinalIgnoreCase) || Description.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || Tags.Any(tag => tag.Equals(query, StringComparison.OrdinalIgnoreCase));

                    public string Summary()
                    {
                        var builder = new System.Text.StringBuilder();
                        builder.Append(Name).Append(" (").Append(Quantity).Append(")");
                        if (Previous is { } previous) builder.Append(" after ").Append(previous.Name);
                        foreach (var tag in Tags) builder.Append(" #").Append(tag);
                        return builder.ToString();
                    }

                    public static {{Model(m)}} Create(int id, string name) => new() { Id = id, Name = name, Amount = id * 1.5m, Quantity = id % 7 };
                }
                """);
        }
        Write(root, name, "Large/GeneratedCatalog.cs", LargeClass("Shared.Core.Large", "GeneratedCatalog"));
        return path;
    }

    public static string Model(int m) => "Model" + m.ToString("000", Invariant);

    /// <summary>A file of about 8,000 lines: a class with a thousand small methods that use the models and each other.</summary>
    private static string LargeClass(string ns, string type)
    {
        var text = new StringBuilder();
        text.Append("using Shared.Core.Models;\n\nnamespace ").Append(ns).Append(";\n\npublic sealed partial class ").Append(type).Append("\n{\n");
        for (int i = 0; i < LargeMethods; i++)
        {
            var model = Model(i % ModelCount);
            text.Append(Invariant, $$"""
                    /// <summary>Entry {{i}}.</summary>
                    public string Describe{{i}}({{model}} item, int count)
                    {
                        var total = item.Total() + count;
                        var name = item.Name.Trim();
                        if (name.Length == 0) return Describe{{(i + 1) % LargeMethods}}(item, count - 1);
                        return string.Join(", ", name, total.ToString(System.Globalization.CultureInfo.InvariantCulture), item.Summary());
                    }

                """);
        }
        text.Append("}\n");
        return text.ToString();
    }

    public static string Domain(int d) => "Domain" + d.ToString("00", Invariant);
    public static string Service(int d, int s) => $"{Domain(d)}Service{s.ToString("000", Invariant)}";

    private static string WriteDomain(string root, int d)
    {
        var name = Domain(d);
        var refs = d == 0 ? References("Shared.Core") : References("Shared.Core", Domain(d - 1));
        var path = Project(root, name, "  <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>\n" + refs);
        for (int s = 0; s < ServicesPerDomain; s++)
        {
            var model = Model((d * 7 + s) % ModelCount);
            var uses = d > 0 && s % 10 == 0 ? $"    private readonly {Domain(d - 1)}.{Service(d - 1, s)} _inner = new();\n" : "";
            var inner = d > 0 && s % 10 == 0 ? " + _inner.Count()" : "";
            Write(root, name, $"Services/{Service(d, s)}.cs", $$"""
                using Shared.Core;
                using Shared.Core.Models;

                namespace {{name}};

                /// <summary>Synthetic service {{s}} of {{name}}.</summary>
                public sealed class {{Service(d, s)}}
                {
                    private readonly IRepository<{{model}}> _repository = new MemoryRepository<{{model}}>();
                {{uses}}
                    public int Count() => _repository.All().Count{{inner}};

                    public {{model}} Add(string name)
                    {
                        var item = {{model}}.Create(_repository.All().Count + 1, name);
                        _repository.Save(item);
                        return item;
                    }

                    public IReadOnlyList<string> Names(string? filter = null)
                    {
                        var names = new List<string>();
                        foreach (var item in _repository.All())
                        {
                            if (filter is not null && !item.Matches(filter)) continue;
                            names.Add(item.Name);
                        }
                        return names;
                    }

                    public decimal Sum() => _repository.All().Sum(item => item.Total());

                    public string Report()
                    {
                        var lines = _repository.All().Select(item => $"{item.Id,5} {item.Name,-20} {item.Total(),10:0.00}");
                        return string.Join(Environment.NewLine, lines);
                    }

                    public async Task<int> RefreshAsync(CancellationToken cancellationToken)
                    {
                        await Task.Delay(1, cancellationToken).ConfigureAwait(false);
                        return Count();
                    }
                }
                """);
        }
        if (d == 0) Write(root, name, "Large/DomainCatalog.cs", LargeClass(name, "DomainCatalog"));
        return path;
    }

    public static string Ui(int u) => "Ui" + u.ToString("00", Invariant);
    public static string View(int v) => "View" + v.ToString("00", Invariant);

    private static string WriteUi(string root, int u)
    {
        var name = Ui(u);
        var path = Project(root, name, "  <PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF></PropertyGroup>\n"
            + References("Shared.Core", Domain(u % DomainCount)));
        Write(root, name, "Themes/Resources.xaml", Resources(name));
        for (int v = 0; v < ViewsPerUi; v++)
        {
            var view = View(v);
            var model = Model((u * 3 + v) % ModelCount);
            Write(root, name, $"Views/{view}.xaml", ViewXaml(name, view, large: u == 0 && v == 0));
            Write(root, name, $"Views/{view}.xaml.cs", $$"""
                using System.Windows;
                using System.Windows.Controls;

                namespace {{name}}.Views;

                public partial class {{view}} : UserControl
                {
                    public {{view}}()
                    {
                        InitializeComponent();
                        DataContext = new ViewModels.{{view}}ViewModel();
                    }

                    private void OnSaveClick(object sender, RoutedEventArgs e) => ((ViewModels.{{view}}ViewModel)DataContext).Save();

                    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) { }
                }
                """);
            Write(root, name, $"ViewModels/{view}ViewModel.cs", $$"""
                using System.Collections.ObjectModel;
                using System.ComponentModel;
                using System.Runtime.CompilerServices;
                using Shared.Core.Models;

                namespace {{name}}.ViewModels;

                public sealed class {{view}}ViewModel : INotifyPropertyChanged
                {
                    private string _name = "{{view}}";
                    private {{model}}? _selected;
                    private readonly {{Domain(u % DomainCount)}}.{{Service(u % DomainCount, v)}} _service = new();

                    public event PropertyChangedEventHandler? PropertyChanged;
                    public string Name { get => _name; set { _name = value; Raise(); } }
                    public string Title => $"{Name} ({Items.Count})";
                    public ObservableCollection<{{model}}> Items { get; } = [];
                    public {{model}}? Selected { get => _selected; set { _selected = value; Raise(); Raise(nameof(Title)); } }
                    public bool IsBusy { get; private set; }

                    public void Save()
                    {
                        IsBusy = true;
                        Items.Add(_service.Add(Name));
                        IsBusy = false;
                        Raise(nameof(Title));
                    }

                    private void Raise([CallerMemberName] string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
                }
                """);
        }
        for (int h = 0; h < HelpersPerUi; h++)
        {
            var model = Model((u + h) % ModelCount);
            Write(root, name, $"Helpers/{name}Helper{h:00}.cs", $$"""
                using System.Globalization;
                using System.Windows;
                using System.Windows.Data;
                using Shared.Core.Models;

                namespace {{name}}.Helpers;

                public sealed class {{name}}Helper{{h:00}} : IValueConverter
                {
                    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
                        value is {{model}} item ? item.Summary() : DependencyProperty.UnsetValue;

                    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;

                    public static string Format({{model}} item, int width)
                    {
                        var name = item.Name.Length > width ? item.Name[..width] : item.Name.PadRight(width);
                        return string.Format(CultureInfo.InvariantCulture, "{0} {1:0.00}", name, item.Total());
                    }
                }
                """);
        }
        return path;
    }

    private static string Resources(string name) => $$"""
        <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
            <SolidColorBrush x:Key="{{name}}AccentBrush" Color="#FF2D7DD2"/>
            <SolidColorBrush x:Key="{{name}}ForegroundBrush" Color="#FF202020"/>
            <Thickness x:Key="{{name}}Padding">8,4</Thickness>
            <Style x:Key="{{name}}Caption" TargetType="TextBlock">
                <Setter Property="Foreground" Value="{StaticResource {{name}}ForegroundBrush}"/>
                <Setter Property="FontSize" Value="12"/>
                <Setter Property="Margin" Value="{StaticResource {{name}}Padding}"/>
            </Style>
            <Style x:Key="{{name}}Button" TargetType="Button">
                <Setter Property="Background" Value="{StaticResource {{name}}AccentBrush}"/>
                <Setter Property="Padding" Value="{StaticResource {{name}}Padding}"/>
            </Style>
        </ResourceDictionary>
        """;

    /// <summary>A view of about 60 lines, or about 1,100 for the large one, binding to its view model and its project's resources.</summary>
    private static string ViewXaml(string project, string view, bool large)
    {
        var rows = new StringBuilder();
        int count = large ? 160 : 4;
        for (int r = 0; r < count; r++)
            rows.Append(Invariant, $$"""
                        <StackPanel Orientation="Horizontal" Margin="{StaticResource {{project}}Padding}">
                            <TextBlock Style="{StaticResource {{project}}Caption}" Text="{Binding Name}"/>
                            <TextBlock Text="{Binding Selected.Description}" Foreground="{StaticResource {{project}}AccentBrush}"/>
                            <TextBox Text="{Binding Selected.Quantity, UpdateSourceTrigger=PropertyChanged}" Width="80"/>
                            <CheckBox IsChecked="{Binding IsBusy, Mode=OneWay}" Content="Busy {{r}}"/>
                            <Button Style="{StaticResource {{project}}Button}" Content="Save {{r}}" Click="OnSaveClick"/>
                        </StackPanel>

                """);
        return $$"""
            <UserControl x:Class="{{project}}.Views.{{view}}"
                         xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
                         xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                         xmlns:vm="clr-namespace:{{project}}.ViewModels"
                         mc:Ignorable="d" d:DataContext="{d:DesignInstance Type=vm:{{view}}ViewModel}">
                <UserControl.Resources>
                    <ResourceDictionary>
                        <ResourceDictionary.MergedDictionaries>
                            <ResourceDictionary Source="/{{project}};component/Themes/Resources.xaml"/>
                        </ResourceDictionary.MergedDictionaries>
                    </ResourceDictionary>
                </UserControl.Resources>
                <Grid>
                    <Grid.RowDefinitions>
                        <RowDefinition Height="Auto"/>
                        <RowDefinition Height="*"/>
                        <RowDefinition Height="Auto"/>
                    </Grid.RowDefinitions>
                    <TextBlock Style="{StaticResource {{project}}Caption}" Text="{Binding Title}"/>
                    <ListBox Grid.Row="1" ItemsSource="{Binding Items}" SelectedItem="{Binding Selected}" DisplayMemberPath="Name" SelectionChanged="OnSelectionChanged"/>
                    <StackPanel Grid.Row="2">
            {{rows}}        </StackPanel>
                </Grid>
            </UserControl>
            """;
    }

    private static string WriteApp(string root)
    {
        const string name = "PerfApp";
        var uis = Enumerable.Range(0, UiCount).Select(Ui).ToArray();
        var path = Project(root, name, "  <PropertyGroup><OutputType>WinExe</OutputType><TargetFramework>net10.0-windows</TargetFramework><UseWPF>true</UseWPF></PropertyGroup>\n"
            + References([.. uis, "Shared.Core"]));
        Write(root, name, "App.xaml", $$"""
            <Application x:Class="PerfApp.App"
                         xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                         StartupUri="MainWindow.xaml">
                <Application.Resources>
                    <ResourceDictionary>
                        <ResourceDictionary.MergedDictionaries>
                            <ResourceDictionary Source="Themes/AppTheme.xaml"/>
                        </ResourceDictionary.MergedDictionaries>
                    </ResourceDictionary>
                </Application.Resources>
            </Application>
            """);
        Write(root, name, "App.xaml.cs", "using System.Windows;\n\nnamespace PerfApp;\n\npublic partial class App : Application { }\n");
        Write(root, name, "Themes/AppTheme.xaml", Resources("App"));
        // Views from other projects are named by type, not as elements: a markup compile of an unbuilt solution cannot resolve those.
        var tabs = string.Concat(uis.Select(ui => $"            <TabItem Header=\"{ui}\" Content=\"{{Binding Title}}\"/>\n"));
        Write(root, name, "MainWindow.xaml", $$"""
            <Window x:Class="PerfApp.MainWindow"
                    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    Title="{Binding Title}" Width="1200" Height="800">
                <DockPanel>
                    <TextBlock DockPanel.Dock="Top" Style="{StaticResource AppCaption}" Text="{Binding Title}"/>
                    <TabControl>
            {{tabs}}        </TabControl>
                </DockPanel>
            </Window>
            """);
        Write(root, name, "MainWindow.xaml.cs", """
            using System.Windows;

            namespace PerfApp;

            public partial class MainWindow : Window
            {
                public MainWindow()
                {
                    InitializeComponent();
                    DataContext = new MainViewModel();
                }
            }
            """);
        Write(root, name, "MainViewModel.cs", "namespace PerfApp;\n\npublic sealed class MainViewModel\n{\n    public string Title => \"PerfPass\";\n}\n");
        for (int f = 0; f < AppFiles; f++)
            Write(root, name, $"Features/Feature{f:00}.cs", $$"""
                using Shared.Core.Models;

                namespace PerfApp.Features;

                public static class Feature{{f:00}}
                {
                    public static string Run({{Model(f)}} item) => item.Summary() + new {{Ui(f % UiCount)}}.ViewModels.View00ViewModel().Title;
                }
                """);
        return path;
    }
}
