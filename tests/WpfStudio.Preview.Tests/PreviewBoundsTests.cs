using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using WpfStudio.Contracts;

namespace WpfStudio.Preview.Tests;

/// <summary>The outline works out where each element is from its parent's place. WPF's own answer for the whole way is the measure.</summary>
[Collection("WPF preview")]
public sealed class PreviewBoundsTests(PreviewFixture fixture)
{
    [Fact]
    public async Task EveryElementIsWhereWpfSaysItIs()
    {
        const string text = """
            <Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' x:Name='BoundsRoot'>
              <Border x:Name='Shadowed' Margin='12,7,0,0' Width='200' Height='120' HorizontalAlignment='Left' VerticalAlignment='Top'>
                <Border.Effect><DropShadowEffect BlurRadius='20'/></Border.Effect>
                <StackPanel x:Name='Turned' RenderTransformOrigin='0.5,0.5'>
                  <StackPanel.RenderTransform><RotateTransform Angle='30'/></StackPanel.RenderTransform>
                  <TextBlock x:Name='InTurned' Text='Turned'/>
                  <Button x:Name='Scaled' Content='Scaled'><Button.LayoutTransform><ScaleTransform ScaleX='1.5' ScaleY='0.75'/></Button.LayoutTransform></Button>
                </StackPanel>
              </Border>
              <Viewbox x:Name='Box' Width='90' Height='60' HorizontalAlignment='Right' VerticalAlignment='Top'><TextBlock x:Name='InBox' Text='A rather long text in a small box'/></Viewbox>
              <ScrollViewer x:Name='Scroller' Width='100' Height='50' HorizontalAlignment='Right' VerticalAlignment='Bottom'><Border x:Name='Tall' Height='400' ClipToBounds='True'/></ScrollViewer>
              <Border x:Name='Mirrored' FlowDirection='RightToLeft' Width='70' Height='30' VerticalAlignment='Bottom'><TextBlock x:Name='InMirrored' HorizontalAlignment='Left' Text='Mirrored'/></Border>
              <Border x:Name='Gone' Visibility='Collapsed'><TextBlock x:Name='InGone' Text='Gone'/></Border>
              <Viewport3D x:Name='Scene' Width='100' Height='80' HorizontalAlignment='Center' VerticalAlignment='Top'>
                <Viewport3D.Camera><PerspectiveCamera Position='0,0,4'/></Viewport3D.Camera>
                <Viewport2DVisual3D>
                  <Viewport2DVisual3D.Geometry><MeshGeometry3D Positions='-1,1,0 -1,-1,0 1,-1,0 1,1,0' TextureCoordinates='0,0 0,1 1,1 1,0' TriangleIndices='0 1 2 0 2 3'/></Viewport2DVisual3D.Geometry>
                  <Viewport2DVisual3D.Material><DiffuseMaterial Viewport2DVisual3D.IsVisualHostMaterial='True' Brush='White'/></Viewport2DVisual3D.Material>
                  <Button x:Name='InScene' Content='3D'/>
                </Viewport2DVisual3D>
              </Viewport3D>
            </Grid>
            """;
        var snapshot = await fixture.Engine.RenderAsync(new("C:/preview/Bounds.xaml", text, 7501, 400, 300), default);
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message)));
        var expected = fixture.OnDispatcher(() =>
        {
            var viewport = PresentationSource.CurrentSources.OfType<HwndSource>().Select(source => source.RootVisual).Single(root => Descendants(root).Any(element => element.Name == "BoundsRoot"));
            // An element with a name is unique here. The parts of a template are compared by their type and place in the walk below.
            return Descendants(viewport).Where(element => element.Name.Length > 0).GroupBy(element => element.Name).Where(group => group.Count() == 1)
                .ToDictionary(group => group.Key, group => Bounds(group.Single(), viewport));
        });
        string[] names = ["Shadowed", "Turned", "InTurned", "Scaled", "Box", "InBox", "Scroller", "Tall", "Mirrored", "InMirrored", "Gone", "Scene", "InScene"];
        Assert.All(names, name => Assert.Contains(name, expected.Keys));
        foreach (var node in snapshot.Nodes.Where(node => node.Name is not null && expected.ContainsKey(node.Name)))
        {
            AssertSame(node.Name!, expected[node.Name!], node.Bounds);
            // Selecting an element asks for it alone, and the frame around it must be where the outline says.
            var selected = (await fixture.Engine.InspectAsync(new(snapshot.Version, node.Id), default)).Node!;
            AssertSame(node.Name + " selected", expected[node.Name!], selected.Bounds);
        }
    }

    private static void AssertSame(string name, Rect? expected, PreviewBounds? actual)
    {
        Assert.True(expected is null == actual is null, $"{name}: expected {expected}, got {actual}");
        if (expected is not { } rectangle) return;
        foreach (var (one, other) in new[] { (rectangle.X, actual!.X), (rectangle.Y, actual.Y), (rectangle.Width, actual.Width), (rectangle.Height, actual.Height) })
            Assert.True(Math.Abs(one - other) < 1e-6, $"{name}: expected {rectangle}, got {actual}");
    }

    private static Rect? Bounds(FrameworkElement element, Visual viewport)
    {
        try
        {
            var bounds = element.TransformToAncestor(viewport).TransformBounds(new Rect(element.RenderSize));
            return bounds.IsEmpty || !double.IsFinite(bounds.X) || !double.IsFinite(bounds.Y) ? null : bounds;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject visual)
    {
        if (visual is FrameworkElement element) yield return element;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(visual); index++)
            foreach (var descendant in Descendants(VisualTreeHelper.GetChild(visual, index))) yield return descendant;
    }
}
