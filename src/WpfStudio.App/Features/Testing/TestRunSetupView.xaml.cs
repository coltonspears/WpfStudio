using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Testing;

/// <summary>The run setup form of the Tests pane. DataContext is <see cref="TestRunSetupViewModel"/>.</summary>
public partial class TestRunSetupView
{
    public TestRunSetupView() => InitializeComponent();

    // The files under the solution are looked for when the list is first opened, not when the form is.
    private void SettingsDropDownOpened(object? sender, EventArgs e)
    {
        if (DataContext is TestRunSetupViewModel setup) setup.FindSettingsFilesAsync().Forget();
    }
}
