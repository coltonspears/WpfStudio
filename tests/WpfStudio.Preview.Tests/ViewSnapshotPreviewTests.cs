using WpfStudio.Contracts;
using WpfStudio.Core.Imaging.SnapshotCompare;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>
/// View snapshots against the real preview host: the pictures it renders are read by the snapshot decoder, a view
/// rendered twice compares as unchanged with the default tolerances, and a changed colour is found where it is.
/// Nothing here asserts exact pixels: software rendering on a build machine may differ in the last bit.
/// </summary>
public sealed class ViewSnapshotPreviewTests
{
    /// <summary>Text, a border with a gradient and a plain square, at fixed places in a 320 × 200 view.</summary>
    private static string View(string square) => $"""
        <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Background="White">
          <Border Margin="20,20,0,0" Width="160" Height="80" HorizontalAlignment="Left" VerticalAlignment="Top"
                  BorderBrush="#334155" BorderThickness="2" CornerRadius="6">
            <Border.Background>
              <LinearGradientBrush StartPoint="0,0" EndPoint="1,1">
                <GradientStop Color="#DBEAFE" Offset="0" />
                <GradientStop Color="#1D4ED8" Offset="1" />
              </LinearGradientBrush>
            </Border.Background>
            <TextBlock Text="Snapshot fixture" FontSize="16" Margin="10" Foreground="#0F172A" />
          </Border>
          <Rectangle Margin="220,120,0,0" Width="40" Height="40" HorizontalAlignment="Left" VerticalAlignment="Top" Fill="{square}" />
        </Grid>
        """;

    private static PreviewRequest Request(string text, long version) => new("C:/preview/SnapshotView.xaml", text, version, 320, 200, ApplicationResourcePath: null);

    /// <summary>A cold preview host can be slow on a shared build machine: the test waits long rather than fail on the product's limit.</summary>
    private static PreviewClient Client() => new(PreviewHostUnderTest.ExecutablePath, TimeSpan.FromMinutes(3));

    private static async Task<byte[]> RenderAsync(PreviewClient client, string text, long version)
    {
        var snapshot = await client.RenderAsync(Request(text, version));
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message)));
        Assert.Equal(version, snapshot.Version);
        Assert.NotNull(snapshot.PngBytes);
        return snapshot.PngBytes!;
    }

    [Fact]
    public async Task AViewRenderedTwiceIsUnchanged()
    {
        await using var client = Client();
        byte[] first = await RenderAsync(client, View("#2563EB"), 1);
        byte[] second = await RenderAsync(client, View("#2563EB"), 2);

        var approved = SnapshotPng.Decode(first);
        var current = SnapshotPng.Decode(second);
        Assert.True(approved.Width >= 320 && approved.Height >= 200, $"The render is {approved.Width} × {approved.Height}.");
        var comparison = SnapshotComparer.Compare(approved, current, SnapshotCompareOptions.Default);
        Assert.True(comparison.IsUnchanged, comparison.Describe(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(SnapshotStatus.Unchanged, SnapshotOutcome.Evaluate(first, second).Status);
    }

    [Fact]
    public async Task AChangedColourIsFoundWhereItIs()
    {
        await using var client = Client();
        byte[] before = await RenderAsync(client, View("#2563EB"), 1);
        byte[] after = await RenderAsync(client, View("#F97316"), 2);

        var comparison = SnapshotComparer.Compare(SnapshotPng.Decode(before), SnapshotPng.Decode(after), SnapshotCompareOptions.Default);

        Assert.Equal(SnapshotDifference.Changed, comparison.Difference);
        var region = Assert.Single(comparison.Regions);
        // The square is at (220, 120) and 40 × 40 in device-independent pixels; the region may round outward by a few pixels at other scales.
        double scale = comparison.CurrentWidth / 320.0;
        Assert.InRange((double)region.X, 210 * scale, 225 * scale);
        Assert.InRange((double)region.Y, 110 * scale, 125 * scale);
        Assert.InRange((double)region.Right, 255 * scale, 270 * scale);
        Assert.InRange((double)region.Bottom, 155 * scale, 170 * scale);
    }
}
