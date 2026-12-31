using System.Text.Json;
using WpfStudio.Contracts;
using WpfStudio.Inspection.Protocol;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>Messages between the editor and the .NET preview host arrive as they were sent.</summary>
public sealed class PreviewWireTests
{
    [Fact]
    public void WhatOneEndWritesTheOtherReads()
    {
        var source = new SourceLocation("C:/preview/View.xaml", 12, 34, 5, 6, "Button");
        var node = new PreviewNode("id", null, "logical", "System.Windows.Controls.Button", "Näme", new(double.NaN, -1.5, double.PositiveInfinity, 0.1), source, true);
        AssertArrives(node);
        AssertArrives(new PreviewDiagnostic("Line 1\nLine \"2\" <\u2028>", "Warning", 1, null, "id", "Text", "binding"));
        AssertArrives(new PreviewBounds(double.NegativeInfinity, double.MaxValue, double.Epsilon, 1d / 3));
        AssertArrives(new PreviewPictureRequest(long.MaxValue, 0.613));
        var snapshot = Arrive(new PreviewSnapshot(3, true, [0, 1, 255], 400, 300, [node], [], "Status", PictureScale: 0.5));
        Assert.Equal((3L, true, 400, 300, "Status", 0.5), (snapshot.Version, snapshot.Success, snapshot.PixelWidth, snapshot.PixelHeight, snapshot.Status!, snapshot.PictureScale));
        Assert.Equal(new byte[] { 0, 1, 255 }, snapshot.PngBytes);
        Assert.Equal(node, Assert.Single(snapshot.Nodes));
        var request = Arrive(new PreviewRequest("C:/preview/View.xaml", "<Grid/>", 4, Mode: PreviewMode.Compiled, Scenario: new("One", DataContextFactory: new("Type", "Method")),
            References: new([new("C:/a.dll", "a.dll")], ["C:/lib"], []), Sample: new(PreviewSampleState.Empty, 3, 7), ReuseUnchanged: true, PictureScale: 0.25));
        Assert.Equal((PreviewMode.Compiled, "Method", "a.dll", 7, true, 0.25), (request.Mode, request.Scenario!.DataContextFactory!.MethodName,
            Assert.Single(request.References!.Assemblies).RelativePath, request.Sample!.ItemCount!.Value, request.ReuseUnchanged, request.PictureScale));
        AssertArrives(new InspectionSourceHint("file:///C:/preview/View.xaml", 1, 2));

        static T Arrive<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, PreviewWire.JsonOptions), PreviewWire.JsonOptions)!;
        static void AssertArrives<T>(T value) => Assert.Equal(value, Arrive(value));
    }

    [Fact]
    public async Task TheClientGetsAPictureOfTheViewItNames()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        var snapshot = await client.RenderAsync(new("C:/preview/Picture.xaml", "<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'/>", 1, 400, 300));
        Assert.True(snapshot.Success, snapshot.Status);
        Assert.Equal(snapshot.PngBytes, (await client.GetPictureAsync(new(1, 1))).PngBytes);
        Assert.Null((await client.GetPictureAsync(new(2, 1))).PngBytes);
    }
}
