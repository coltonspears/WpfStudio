using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio.Shell;
using WpfStudio.Extensibility.Ide;
using WpfStudio.Extensions.Host.Theming;
using WpfStudio.Extensions.Tests.Host;
using Task = System.Threading.Tasks.Task;

namespace WpfStudio.Extensions.Tests.Theming;

/// <summary>
/// The colors that extensions look up under Visual Studio's names.
/// </summary>
[Collection(HostCollection.Name)]
public sealed class ThemeResourcesTests(UiThread ui)
{
    [Fact]
    public Task NewThemeChangesAllColorsAtOnce() => ui.RunAsync(() =>
    {
        var theme = new OneColor { Color = 0xFF102030 };
        var resources = new ThemeResources(theme);
        var used = Application.Current.Resources.MergedDictionaries;
        resources.Attach(Application.Current);
        try
        {
            var changes = 0;
            ((INotifyCollectionChanged)used.Last().MergedDictionaries).CollectionChanged += (_, _) => changes++;
            Assert.Equal("#FF102030", ColorInUse());

            theme.Color = 0xFF405060;
            resources.Refresh();

            Assert.Equal("#FF405060", ColorInUse());
            Assert.Equal(1, changes);
        }
        finally
        {
            used.RemoveAt(used.Count - 1);
        }

        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("VsBrush.Window", "#FF102030")]
    [InlineData("VsColor.Window", "#FF102030")]
    [InlineData("VsFont.EnvironmentFontFamily", null)]
    public Task ColorsAndFontsAreFoundByTheirText(string key, string? color) => ui.RunAsync(() =>
    {
        WhileAttached(new OneColor { Color = 0xFF102030 }, () =>
        {
            var found = Application.Current.TryFindResource(key);

            Assert.NotNull(found);
            Assert.Equal(color ?? found.ToString(), found.ToString());
        });

        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(155)]
    [InlineData(90)]
    public Task TextHasTheSizeOfItsStyle(int percent) => ui.RunAsync(() =>
    {
        WhileAttached(new OneColor(), () =>
        {
            var key = percent == 155 ? VsResourceKeys.TextBlockEnvironment155PercentFontSizeStyleKey : VsResourceKeys.TextBlockEnvironment90PercentFontSizeStyleKey;
            var text = new TextBlock
            {
                Style = (Style)Application.Current.FindResource(key)
            };

            Assert.Equal(SystemFonts.MessageFontSize * percent / 100, text.FontSize, 3);
        });

        return Task.CompletedTask;
    });

    private static void WhileAttached(OneColor theme, Action check)
    {
        new ThemeResources(theme).Attach(Application.Current);
        try
        {
            check();
        }
        finally
        {
            var used = Application.Current.Resources.MergedDictionaries;
            used.RemoveAt(used.Count - 1);
        }
    }

    private static string? ColorInUse() => Application.Current.TryFindResource(VsBrushes.WindowKey)?.ToString();

    private sealed class OneColor : IIdeTheme
    {
        public uint Color { get; set; }

        public uint ColorOf(string name) => Color;

        public object? DrawIcon(string name) => null;
    }
}
