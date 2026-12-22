namespace WpfStudio.Core.Wpf;

/// <summary>The text of each file scaffolding creates. Lines end in \n; the caller converts them when it writes the change.</summary>
public static class ScaffoldTemplates
{
    private const string PresentationNamespace = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    public static string UserControlXaml(string ns, string name) =>
        $"<UserControl x:Class=\"{ns}.{name}\"\n    xmlns=\"{PresentationNamespace}\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n    xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\"\n    xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"\n    mc:Ignorable=\"d\" d:DesignWidth=\"800\" d:DesignHeight=\"450\">\n    <Grid>\n    </Grid>\n</UserControl>\n";

    public static string UserControlCode(string ns, string name) =>
        $"using System.Windows.Controls;\n\nnamespace {ns};\n\npublic partial class {name} : UserControl\n{{\n    public {name}() => InitializeComponent();\n}}\n";

    public static string WindowXaml(string ns, string name) =>
        $"<Window x:Class=\"{ns}.{name}\"\n    xmlns=\"{PresentationNamespace}\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n    xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\"\n    xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"\n    mc:Ignorable=\"d\" Title=\"{name}\" Width=\"800\" Height=\"450\">\n    <Grid>\n    </Grid>\n</Window>\n";

    public static string WindowCode(string ns, string name) =>
        $"using System.Windows;\n\nnamespace {ns};\n\npublic partial class {name} : Window\n{{\n    public {name}() => InitializeComponent();\n}}\n";

    public static string PageXaml(string ns, string name) =>
        $"<Page x:Class=\"{ns}.{name}\"\n    xmlns=\"{PresentationNamespace}\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n    xmlns:d=\"http://schemas.microsoft.com/expression/blend/2008\"\n    xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\"\n    mc:Ignorable=\"d\" Title=\"{name}\" d:DesignWidth=\"800\" d:DesignHeight=\"450\">\n    <Grid>\n    </Grid>\n</Page>\n";

    public static string PageCode(string ns, string name) =>
        $"using System.Windows.Controls;\n\nnamespace {ns};\n\npublic partial class {name} : Page\n{{\n    public {name}() => InitializeComponent();\n}}\n";

    /// <summary>A lookless control: its look is the style <see cref="GenericStyle"/> writes into Themes/Generic.xaml.</summary>
    public static string CustomControl(string ns, string name) =>
        $"using System.Windows;\nusing System.Windows.Controls;\n\nnamespace {ns};\n\npublic class {name} : Control\n{{\n    static {name}() => DefaultStyleKeyProperty.OverrideMetadata(typeof({name}), new FrameworkPropertyMetadata(typeof({name})));\n}}\n";

    /// <summary>The default style of a custom control, as an element of Themes/Generic.xaml whose <paramref name="prefix"/> maps the control's namespace.</summary>
    public static string GenericStyle(string prefix, string name) =>
        $"    <Style TargetType=\"{{x:Type {prefix}:{name}}}\">\n        <Setter Property=\"Template\">\n            <Setter.Value>\n                <ControlTemplate TargetType=\"{{x:Type {prefix}:{name}}}\">\n                    <Border Background=\"{{TemplateBinding Background}}\" BorderBrush=\"{{TemplateBinding BorderBrush}}\" BorderThickness=\"{{TemplateBinding BorderThickness}}\">\n                    </Border>\n                </ControlTemplate>\n            </Setter.Value>\n        </Setter>\n    </Style>\n";

    public static string GenericDictionary(string ns, string name) =>
        $"<ResourceDictionary xmlns=\"{PresentationNamespace}\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n    xmlns:local=\"clr-namespace:{ns}\">\n{GenericStyle("local", name)}</ResourceDictionary>\n";

    /// <summary>Tells WPF that the assembly's own Themes/Generic.xaml holds the default styles of its controls.</summary>
    public const string ThemeInfo = "using System.Windows;\n\n[assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)]\n";

    public static string ViewModel(string ns, string name, bool partialProperties) =>
        $"using System.Threading;\nusing System.Threading.Tasks;\nusing CommunityToolkit.Mvvm.ComponentModel;\nusing CommunityToolkit.Mvvm.Input;\n\nnamespace {ns};\n\npublic partial class {name} : ObservableObject\n{{\n{Property("Title", partialProperties)}\n    [RelayCommand]\n    private async Task RefreshAsync(CancellationToken cancellationToken)\n    {{\n        await Task.CompletedTask;\n    }}\n}}\n";

    /// <summary>A view model for a project without CommunityToolkit.Mvvm. <paramref name="nullable"/> says whether the project annotates nullable references.</summary>
    public static string PlainViewModel(string ns, string name, bool nullable) =>
        $"using System.Collections.Generic;\nusing System.ComponentModel;\nusing System.Runtime.CompilerServices;\n\nnamespace {ns};\n\npublic class {name} : INotifyPropertyChanged\n{{\n    private string _title = string.Empty;\n\n    public event PropertyChangedEventHandler{(nullable ? "?" : "")} PropertyChanged;\n\n    public string Title\n    {{\n        get => _title;\n        set => SetProperty(ref _title, value);\n    }}\n\n    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string{(nullable ? "?" : "")} propertyName = null)\n    {{\n        if (EqualityComparer<T>.Default.Equals(field, value)) return false;\n        field = value;\n        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));\n        return true;\n    }}\n}}\n";

    public static string ResourceDictionary(string name) =>
        $"<ResourceDictionary xmlns=\"{PresentationNamespace}\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n    <SolidColorBrush x:Key=\"{name}Brush\" Color=\"#407FA3\" />\n</ResourceDictionary>\n";

    public static string Converter(string ns, string name) =>
        $"using System;\nusing System.Globalization;\nusing System.Windows;\nusing System.Windows.Data;\n\nnamespace {ns};\n\n[ValueConversion(typeof(object), typeof(object))]\npublic sealed class {name} : IValueConverter\n{{\n    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value;\n    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => DependencyProperty.UnsetValue;\n}}\n";

    public static string AttachedProperty(string ns, string name) =>
        $"using System.Windows;\n\nnamespace {ns};\n\npublic static class {name}\n{{\n    public static readonly DependencyProperty IsEnabledProperty =\n        DependencyProperty.RegisterAttached(\"IsEnabled\", typeof(bool), typeof({name}), new PropertyMetadata(false, OnIsEnabledChanged));\n\n    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);\n    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);\n\n    private static void OnIsEnabledChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)\n    {{\n    }}\n}}\n";

    /// <summary>A behavior of Microsoft.Xaml.Behaviors.Wpf, attached to any element and subscribed to its Loaded event.</summary>
    public static string Behavior(string ns, string name) =>
        $"using System.Windows;\nusing Microsoft.Xaml.Behaviors;\n\nnamespace {ns};\n\npublic sealed class {name} : Behavior<FrameworkElement>\n{{\n    protected override void OnAttached()\n    {{\n        base.OnAttached();\n        AssociatedObject.Loaded += OnLoaded;\n    }}\n\n    protected override void OnDetaching()\n    {{\n        AssociatedObject.Loaded -= OnLoaded;\n        base.OnDetaching();\n    }}\n\n    private void OnLoaded(object sender, RoutedEventArgs e)\n    {{\n    }}\n}}\n";

    public static string DataTemplates(string ns, string viewName, string viewModelName) =>
        $"<ResourceDictionary xmlns=\"{PresentationNamespace}\"\n    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n    xmlns:local=\"clr-namespace:{ns}\">\n    <DataTemplate DataType=\"{{x:Type local:{viewModelName}}}\">\n        <local:{viewName} />\n    </DataTemplate>\n</ResourceDictionary>\n";

    /// <summary>A partial property needs C# 14 and toolkit 8.4; anything older gets the classic backing field and <c>SetProperty</c>.</summary>
    public static string Property(string name, bool partialProperties) => partialProperties
        ? $"    [ObservableProperty]\n    public partial string {name} {{ get; set; }} = string.Empty;\n"
        : $"    private string _{char.ToLowerInvariant(name[0])}{name[1..]} = string.Empty;\n    public string {name}\n    {{\n        get => _{char.ToLowerInvariant(name[0])}{name[1..]};\n        set => SetProperty(ref _{char.ToLowerInvariant(name[0])}{name[1..]}, value);\n    }}\n";
}
