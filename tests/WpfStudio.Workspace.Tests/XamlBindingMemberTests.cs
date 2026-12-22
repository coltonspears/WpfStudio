using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using WpfStudio.Workspace.Xaml;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// "Create property" and "Create command" for a binding its view model cannot satisfy: the member is written the way the class
/// already writes its members. The toolkit's attributes are stand-ins with the real names; no source generator runs.
/// </summary>
public sealed class XamlBindingMemberTests : IDisposable
{
    private const string Toolkit = """
        namespace CommunityToolkit.Mvvm.ComponentModel
        {
            public class ObservableObject { }
            [System.AttributeUsage(System.AttributeTargets.All)] public sealed class ObservablePropertyAttribute : System.Attribute { }
        }
        namespace CommunityToolkit.Mvvm.Input
        {
            [System.AttributeUsage(System.AttributeTargets.Method)] public sealed class RelayCommandAttribute : System.Attribute { }
            public sealed class RelayCommand : System.Windows.Input.ICommand
            {
                public RelayCommand(System.Action execute) { }
                public event System.EventHandler? CanExecuteChanged { add { } remove { } }
                public bool CanExecute(object? parameter) => true;
                public void Execute(object? parameter) { }
            }
        }
        namespace System.Windows { public enum Visibility { Visible, Hidden, Collapsed } }
        """;

    private const string View = """
        <UserControl xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                     xmlns:d="http://schemas.microsoft.com/expression/blend/2008" xmlns:vm="clr-namespace:Demo"
                     d:DataContext="{d:DesignInstance Type=vm:OrderViewModel}">
            <StackPanel>
                <TextBox Text="{Binding Total, Mode=TwoWay}" />
                <CheckBox IsChecked="{Binding IsRush}" />
                <ListBox ItemsSource="{Binding Lines}" SelectedItem="{Binding Current}" />
                <TextBlock Text="{Binding Count, Converter={StaticResource Format}}" />
                <Button Command="{Binding SaveCommand}" />
                <TextBlock Text="{Binding Customer.Name}" Visibility="{Binding Detail}" />
            </StackPanel>
        </UserControl>
        """;

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "WpfStudio-BindingMember-" + Guid.NewGuid().ToString("N"));
    private readonly XamlLanguageService _service = new();

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task AToolkitViewModelGetsAPartialObservablePropertyAfterItsLastOne()
    {
        var model = Lines("""
            using System.Collections.ObjectModel;
            using CommunityToolkit.Mvvm.ComponentModel;

            namespace Demo;

            public sealed record OrderLine(string Product);

            public partial class OrderViewModel : ObservableObject
            {
                [ObservableProperty]
                public partial string Name { get; set; } = "";

                public ObservableCollection<OrderLine> Lines { get; } = [];

                public void Clear()
                {
                }
            }
            """);
        Assert.Equal(Lines("""
            using System.Collections.ObjectModel;
            using CommunityToolkit.Mvvm.ComponentModel;

            namespace Demo;

            public sealed record OrderLine(string Product);

            public partial class OrderViewModel : ObservableObject
            {
                [ObservableProperty]
                public partial string Name { get; set; } = "";

                public ObservableCollection<OrderLine> Lines { get; } = [];

                [ObservableProperty]
                public partial string Total { get; set; } = "";

                public void Clear()
                {
                }
            }
            """), await GenerateAsync(model, "Total", command: false));
        Assert.Contains("public partial OrderLine? Current { get; set; }", await GenerateAsync(model, "Current", command: false));
        Assert.Contains("public partial bool IsRush { get; set; }", await GenerateAsync(model, "IsRush", command: false));
        Assert.Contains("public partial object? Count { get; set; }", await GenerateAsync(model, "Count", command: false));
        Assert.Contains("public partial global::System.Windows.Visibility Detail { get; set; }".Replace("global::System.Windows.", "System.Windows.", StringComparison.Ordinal),
            await GenerateAsync(model, "Detail", command: false));
        Assert.EndsWith(Lines("""
                public void Clear()
                {
                }

                [RelayCommand]
                private void Save()
                {
                }
            }
            """), (await GenerateAsync(model.Replace("using CommunityToolkit.Mvvm.ComponentModel;", "using CommunityToolkit.Mvvm.ComponentModel;\nusing CommunityToolkit.Mvvm.Input;", StringComparison.Ordinal),
            "SaveCommand", command: true)).TrimEnd());
    }

    [Fact]
    public async Task AViewModelWithSetPropertyGetsABackingFieldAndASetter()
    {
        var model = "using System.Runtime.CompilerServices;\r\nnamespace Demo;\r\npublic abstract class Bindable\r\n{\r\n\tprotected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null) { field = value; return true; }\r\n}\r\npublic class OrderViewModel : Bindable\r\n{\r\n\tprivate string _name = \"\";\r\n\r\n\tpublic string Name\r\n\t{\r\n\t\tget => _name;\r\n\t\tset => SetProperty(ref _name, value);\r\n\t}\r\n}\r\n";
        Assert.Equal("using System.Runtime.CompilerServices;\r\nnamespace Demo;\r\npublic abstract class Bindable\r\n{\r\n\tprotected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? name = null) { field = value; return true; }\r\n}\r\npublic class OrderViewModel : Bindable\r\n{\r\n\tprivate string _name = \"\";\r\n\r\n\tpublic string Name\r\n\t{\r\n\t\tget => _name;\r\n\t\tset => SetProperty(ref _name, value);\r\n\t}\r\n\r\n\tprivate bool _isRush;\r\n\r\n\tpublic bool IsRush\r\n\t{\r\n\t\tget => _isRush;\r\n\t\tset => SetProperty(ref _isRush, value);\r\n\t}\r\n}\r\n",
            await GenerateAsync(model, "IsRush", command: false));
    }

    [Fact]
    public async Task ANewMemberGoesAfterTheCommentThatEndsTheLastMembersLine()
    {
        var model = "namespace Demo;\npublic class OrderViewModel\n{\n    public int Count { get; set; } // units\n}\n";
        Assert.Equal("namespace Demo;\npublic class OrderViewModel\n{\n    public int Count { get; set; } // units\n    public string Total { get; set; } = \"\";\n}\n",
            await GenerateAsync(model, "Total", command: false));
    }

    [Fact]
    public async Task AViewModelThatRaisesPropertyChangedItselfGetsTheSameAndAPlainClassAnAutoProperty()
    {
        var notifying = Lines("""
            using System.ComponentModel;
            namespace Demo;
            public class OrderViewModel : INotifyPropertyChanged
            {
                public event PropertyChangedEventHandler? PropertyChanged;
                protected void OnPropertyChanged(string name) => PropertyChanged?.Invoke(this, new(name));
            }
            """);
        Assert.Contains(Lines("""
                private string total = "";

                public string Total
                {
                    get => total;
                    set
                    {
                        if (System.Collections.Generic.EqualityComparer<string>.Default.Equals(total, value)) return;
                        total = value;
                        OnPropertyChanged(nameof(Total));
                    }
                }
            """), (await GenerateAsync(notifying.Replace("{\n    public event", "{\n    private int count;\n    public event", StringComparison.Ordinal), "Total", command: false)));

        var plain = "namespace Demo;\npublic class OrderViewModel { }\n";
        Assert.Equal("namespace Demo;\npublic class OrderViewModel {\n    public string Total { get; set; } = \"\";\n}\n", await GenerateAsync(plain, "Total", command: false));
        Assert.Contains("public System.Windows.Input.ICommand SaveCommand { get; } = new CommunityToolkit.Mvvm.Input.RelayCommand(() => { });",
            await GenerateAsync(plain, "SaveCommand", command: true));
    }

    [Fact]
    public async Task NothingIsFoundForAMiddleStepAKnownMemberOrAnUnknownSource()
    {
        var model = "using System.Collections.ObjectModel;\nnamespace Demo;\npublic record OrderLine(string Product);\npublic class OrderViewModel { public ObservableCollection<OrderLine> Lines { get; } = []; public string Total { get; set; } = \"\"; }\n";
        var (compilation, _) = await CreateAsync(model);
        Assert.Null(_service.FindMissingMember(View, View.IndexOf("Total", StringComparison.Ordinal), compilation));
        Assert.Null(_service.FindMissingMember(View, View.IndexOf("Customer", StringComparison.Ordinal) + 1, compilation));
        var unknown = View.Replace(" d:DataContext=\"{d:DesignInstance Type=vm:OrderViewModel}\"", "", StringComparison.Ordinal);
        Assert.Null(_service.FindMissingMember(unknown, unknown.IndexOf("IsRush", StringComparison.Ordinal), compilation));
    }

    // ------------------------------------------------------------------ Helpers

    private static string Lines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private async Task<string> GenerateAsync(string model, string name, bool command)
    {
        var (compilation, solution) = await CreateAsync(model);
        var missing = _service.FindMissingMember(View, View.IndexOf(name, StringComparison.Ordinal) + 1, compilation);
        Assert.NotNull(missing);
        Assert.Equal(name, missing.Name);
        var proposal = await XamlBindingMemberGenerator.CreateAsync(solution, compilation, missing, command);
        Assert.NotNull(proposal);
        Assert.Equal(model, proposal.OriginalText);
        var after = proposal.OriginalText.Remove(proposal.Edit.Start, proposal.Edit.Length).Insert(proposal.Edit.Start, proposal.Edit.NewText);
        var expectedName = command && after.Contains("[RelayCommand]", StringComparison.Ordinal) ? name[..^"Command".Length] : name;
        Assert.True(after.AsSpan(proposal.NameOffset).StartsWith(expectedName, StringComparison.Ordinal) || after.AsSpan(proposal.NameOffset).StartsWith("_", StringComparison.Ordinal),
            after[proposal.NameOffset..Math.Min(after.Length, proposal.NameOffset + 20)]);
        return after;
    }

    private async Task<(Compilation Compilation, Solution Solution)> CreateAsync(string model)
    {
        Directory.CreateDirectory(_directory);
        var workspace = new AdhocWorkspace();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        var project = workspace.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(), VersionStamp.Create(), "Demo", "Demo", LanguageNames.CSharp,
            parseOptions: new CSharpParseOptions(LanguageVersion.Preview),
            compilationOptions: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable),
            metadataReferences: references));
        foreach (var (name, text) in new[] { ("Toolkit.cs", Toolkit), ("OrderViewModel.cs", model) })
        {
            var path = Path.Combine(_directory, name);
            await File.WriteAllTextAsync(path, text);
            workspace.AddDocument(DocumentInfo.Create(DocumentId.CreateNewId(project.Id), name,
                loader: TextLoader.From(TextAndVersion.Create(SourceText.From(text), VersionStamp.Create(), path)), filePath: path));
        }
        var solution = workspace.CurrentSolution;
        return ((await solution.Projects.Single().GetCompilationAsync())!, solution);
    }
}
