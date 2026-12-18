using WpfStudio.Core.Xaml.TemplateCopy;

namespace WpfStudio.Core.Tests.TemplateCopy;

/// <summary>Turning XamlWriter's output into a resource that reads as if written in the target file.</summary>
public sealed class TemplateCopyMarkupTests
{
    private const string Presentation = TemplateCopyTarget.Presentation;
    private const string Language = TemplateCopyTarget.Language;
    private static readonly Dictionary<string, string> WindowScope = new() { [""] = Presentation, ["x"] = Language };

    private static TemplateCopyMarkup Build(string writer, IReadOnlyDictionary<string, string> scope, TemplateCopyKind kind = TemplateCopyKind.Template,
        string? key = "ButtonTemplate1", string type = "Button", IReadOnlyCollection<string>? used = null) =>
        TemplateCopyMarkupBuilder.Build(new(writer.ReplaceLineEndings("\n"), kind, type, key, scope, used ?? [.. scope.Keys.Where(prefix => prefix.Length > 0)], "  ", "  ", "\n"));

    [Fact]
    public void TheButtonTemplateGetsAKeyATargetTypeTheFilesPrefixesAndItsIndentation()
    {
        var markup = Build(TemplateCopySamples.Small, WindowScope);

        Assert.Null(markup.Error);
        Assert.Empty(markup.AddedNamespaces);
        Assert.Equal("""
              <ControlTemplate x:Key="ButtonTemplate1" TargetType="{x:Type Button}">
                <Border Background="{TemplateBinding Panel.Background}" Name="border">
                  <ContentPresenter />
                </Border>
              </ControlTemplate>
            """.ReplaceLineEndings("\n"), markup.Text);
    }

    [Fact]
    public void TheCoreLibraryIsWrittenAsMscorlibAndAnExistingDeclarationOfItIsReused()
    {
        var added = Build(TemplateCopySamples.ButtonTemplate, WindowScope);
        Assert.Equal([new KeyValuePair<string, string>("s", "clr-namespace:System;assembly=mscorlib")], added.AddedNamespaces);
        Assert.Contains("<s:Boolean>True</s:Boolean>", added.Text);
        Assert.DoesNotContain("xmlns", added.Text);
        Assert.DoesNotContain("System.Private.CoreLib", added.Text);
        Assert.Contains("<DynamicResource ResourceKey=\"{x:Static SystemColors.HighlightBrushKey}\" />", added.Text);
        Assert.Contains("TargetName=\"border\"", added.Text);

        var reused = Build(TemplateCopySamples.ButtonTemplate, new Dictionary<string, string>(WindowScope) { ["sys"] = "clr-namespace:System;assembly=System.Runtime" });
        Assert.Empty(reused.AddedNamespaces);
        Assert.Contains("<sys:Boolean>True</sys:Boolean>", reused.Text);
    }

    [Fact]
    public void ALanguagePrefixOtherThanXIsUsedForTheKeyAndInsideValues()
    {
        var markup = Build(TemplateCopySamples.ButtonTemplate, new Dictionary<string, string> { [""] = Presentation, ["xaml"] = Language, ["s"] = "clr-namespace:System;assembly=mscorlib" });
        Assert.Empty(markup.AddedNamespaces);
        Assert.StartsWith("  <ControlTemplate xaml:Key=\"ButtonTemplate1\" TargetType=\"{xaml:Type Button}\">", markup.Text);
        Assert.Contains("{xaml:Static SystemColors.HighlightBrushKey}", markup.Text);
        Assert.DoesNotContain("{x:", markup.Text);
    }

    [Fact]
    public void TheComboBoxThemeChromeGetsADeclarationANoteAndAFreePrefixInNamesAndValues()
    {
        var markup = Build(TemplateCopySamples.ComboBoxTemplate, WindowScope, key: "ComboBoxTemplate1", type: "ComboBox");
        Assert.Equal([new KeyValuePair<string, string>("mwt", "clr-namespace:Microsoft.Windows.Themes;assembly=PresentationFramework.Aero2")], markup.AddedNamespaces);
        Assert.Contains("PresentationFramework.Aero2", Assert.Single(markup.Notes));
        Assert.Contains("<mwt:SystemDropShadowChrome Color=\"#00FFFFFF\"", markup.Text);
        Assert.Contains("Property=\"mwt:SystemDropShadowChrome.Color\"", markup.Text);
        Assert.Contains("{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource Mode=TemplatedParent}}", markup.Text);
        Assert.Contains("{DynamicResource {x:Static SystemParameters.VerticalScrollBarWidthKey}}", markup.Text);

        // "mwt" means something else somewhere in the file, so a new declaration on the root must not shadow it.
        var renamed = Build(TemplateCopySamples.ComboBoxTemplate, WindowScope, key: "ComboBoxTemplate1", type: "ComboBox", used: ["x", "mwt"]);
        Assert.Equal("mwt2", Assert.Single(renamed.AddedNamespaces).Key);
        Assert.Contains("<mwt2:SystemDropShadowChrome", renamed.Text);
        Assert.Contains("</mwt2:SystemDropShadowChrome>", renamed.Text);
        Assert.Contains("Property=\"mwt2:SystemDropShadowChrome.Color\"", renamed.Text);
    }

    [Fact]
    public void AFileWhoseDefaultNamespaceIsNotWpfsGetsWpfsDeclaredOnTheCopy()
    {
        var markup = Build(TemplateCopySamples.Small, new Dictionary<string, string> { [""] = "urn:other", ["p"] = Presentation, ["x"] = Language });
        Assert.StartsWith($"  <ControlTemplate x:Key=\"ButtonTemplate1\" TargetType=\"{{x:Type Button}}\" xmlns=\"{Presentation}\">", markup.Text);
        Assert.Contains("<Border Background=\"{TemplateBinding Panel.Background}\"", markup.Text);
    }

    [Fact]
    public void AStyleCopyKeepsItsSettersAndTemplateAndAnImplicitOneHasNoKey()
    {
        var keyed = Build(TemplateCopySamples.ButtonStyle, WindowScope, TemplateCopyKind.Style, "ButtonStyle1");
        Assert.StartsWith("  <Style x:Key=\"ButtonStyle1\" TargetType=\"{x:Type Button}\">", keyed.Text);
        Assert.Contains("<Setter Property=\"Control.Template\">", keyed.Text);
        Assert.Contains("<ControlTemplate TargetType=\"ButtonBase\">", keyed.Text);
        Assert.Contains("<SolidColorBrush>#FFDDDDDD</SolidColorBrush>", keyed.Text);

        var implicitStyle = Build(TemplateCopySamples.ButtonStyle, WindowScope, TemplateCopyKind.Style, null);
        Assert.StartsWith("  <Style TargetType=\"{x:Type Button}\">", implicitStyle.Text);
    }

    [Fact]
    public void TheWrongKindOrUnreadableXamlIsRefusedWithAReason()
    {
        Assert.Contains("Expected a Style", Build(TemplateCopySamples.Small, WindowScope, TemplateCopyKind.Style).Error);
        Assert.Contains("could not be read", Build("<ControlTemplate", WindowScope).Error);
        Assert.NotNull(Build(TemplateCopySamples.Small, WindowScope, key: " ").Error);
    }

    [Fact]
    public void SpecialCharactersInValuesAreEscapedAgain()
    {
        var markup = Build("""<ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"><TextBlock Text="a &amp; &quot;b&quot; &lt; c" /></ControlTemplate>""", WindowScope);
        Assert.Contains("Text=\"a &amp; &quot;b&quot; &lt; c\"", markup.Text);
    }
}
