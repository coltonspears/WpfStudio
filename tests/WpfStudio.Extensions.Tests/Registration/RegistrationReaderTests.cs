using WpfStudio.Extensions.Registration;

namespace WpfStudio.Extensions.Tests.Registration;

public sealed class RegistrationReaderTests
{
    private const string Package = "{11111111-2222-3333-4444-555555555555}";
    private const string Other = "{22222222-2222-3333-4444-555555555555}";

    [Fact]
    public void ReadPackageHasItsClassAndFile()
    {
        var package = Assert.Single(Read($"""
            [$RootKey$\Packages\{Package}]
            @="Sample"
            "InprocServer32"="$WinDir$\SYSTEM32\MSCOREE.DLL"
            "Class"="Sample.Package"
            "CodeBase"="$PackageFolder$\bin\Sample.dll"
            "AllowsBackgroundLoad"=dword:00000001
            """).Packages);

        Assert.Equal(new PackageRegistration(new Guid(Package), "Sample", "Sample.Package", "ext/bin/Sample.dll", true), package);
    }

    [Fact]
    public void ReadAutoLoadKnowsWhatRulesReplace()
    {
        var loads = Read($"""
            [$RootKey$\AutoLoadPackages\{Other}]
            "{Package}"=dword:00000002
            [$RootKey$\AutoLoadPackages\{Package}]
            "{Package}"=dword:00000003
            """).AutoLoads;

        Assert.Equal([false, true], loads.Select(load => load.IsSkippedByRules));
    }

    [Fact]
    public void ReadToolWindowHasItsPlaceAndConditions()
    {
        var window = Assert.Single(Read($"""
            [$RootKey$\ToolWindows\{Other}]
            @="{Package}"
            "Name"="Sample.Window"
            "Style"="Tabbed"
            "Window"="3ae79031-e1bc-11d0-8f78-00a0c9110057"
            "MultiInstances"=dword:00000001
            [$RootKey$\ToolWindows\{Other}\Visibility]
            "f1536ef8-92ec-443c-9ed7-fdadf150da82"=dword:00000000
            """).ToolWindows);

        Assert.Equal("Sample.Window", window.ClassName);
        Assert.Equal(new Guid("3ae79031-e1bc-11d0-8f78-00a0c9110057"), window.NextTo);
        Assert.True(window.HasManyInstances);
        Assert.Equal(new Guid("f1536ef8-92ec-443c-9ed7-fdadf150da82"), Assert.Single(window.ShownIn));
    }

    [Fact]
    public void ReadOptionsPageSkipsItsHeading()
    {
        var page = Assert.Single(Read($$"""
            [$RootKey$\ToolsOptionsPages\Sample]
            @="#100"
            "Package"="{{Package}}"
            [$RootKey$\ToolsOptionsPages\Sample\General]
            "Package"="{{Package}}"
            "Page"="{{Other}}"
            """).OptionsPages);

        Assert.Equal(new OptionsPageRegistration("Sample", "General", new Guid(Package), new Guid(Other)), page);
    }

    [Fact]
    public void ReadMenuHasItsResource()
    {
        var menu = Assert.Single(Read($"""
            [$RootKey$\Menus]
            "{Package}"=", Menus.ctmenu, 3"
            """).Menus);

        Assert.Equal(new MenuRegistration(new Guid(Package), "Menus.ctmenu", 3), menu);
    }

    [Fact]
    public void ReadRuleHasItsTerms()
    {
        var rule = Assert.Single(Read($"""
            [$RootKey$\UIContextRules\{Other}]
            @="Auto load"
            "Expression"="CSharp & !Empty"
            "CSharp"="SolutionHasProjectCapability:CSharp"
            "Empty"="ActiveProjectFlavor"
            "Delay"=dword:00000064
            """).Rules);

        Assert.Equal("CSharp & !Empty", rule.Expression);
        Assert.Equal(100, rule.DelayMilliseconds);
        Assert.Equal("SolutionHasProjectCapability:CSharp", rule.Terms["csharp"]);
        Assert.Equal(2, rule.Terms.Count);
    }

    [Fact]
    public void ReadFoldersAndGenerators()
    {
        var registration = Read($$"""
            [$RootKey$\Languages\CodeExpansions\CSharp\Paths]
            "Mine"="$PackageFolder$\Snippets\CSharp\Mine"
            [$RootKey$\TextMate\Repositories]
            "Mine"="$PackageFolder$\Grammars"
            [$RootKey$\Generators\{FAE04EC1-301F-11D3-BF4B-00C04F79EFBC}\Mine]
            @="Makes things"
            "CLSID"="{{Other}}"
            [$RootKey$\Editors\{{Other}}]
            "Package"="{{Package}}"
            """);

        Assert.Equal(new FolderRegistration("Mine", "CSharp", "ext/Snippets/CSharp/Mine"), Assert.Single(registration.Snippets));
        Assert.Equal("ext/Grammars", Assert.Single(registration.Grammars).Folder);
        Assert.Equal("Mine", Assert.Single(registration.Generators).Name);
        Assert.Equal(["Editors"], registration.Unread);
    }

    private static ExtensionRegistration Read(string text) => RegistrationReader.Read(PkgdefReader.Read(text), "ext");
}
