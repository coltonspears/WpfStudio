namespace WpfStudio.App.Tests;

/// <summary>The user guide's WPF and XAML scenes; see ShellSmokeTests.GuideScenes.cs for the shared helpers.</summary>
public sealed partial class ShellSmokeTests
{
    private static Dictionary<string, Func<GuideStage, GuideRecorder, Task>> XamlGuideScenes() => new()
    {
    };
}
