using System.IO;
using WpfStudio.Contracts;
using WpfStudio.Runtime.Design;

namespace WpfStudio.Preview.Tests;

/// <summary>A build in a folder beside the project, as solutions with one output folder have it, and a program that runs from there.</summary>
public sealed class PreviewOutputFolderTests : IDisposable
{
    private const string View = "<UserControl xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:local='clr-namespace:WpfStudio.PreviewFixture'>"
        + "<UserControl.Resources><local:FixtureToken x:Key='Token' Label='From the shared folder'/></UserControl.Resources><TextBlock x:Name='Subject' Text='{Binding Label, Source={StaticResource Token}}'/></UserControl>";
    private readonly string _root = Directory.CreateTempSubdirectory("WpfStudio.OutputFolder.").FullName;
    private readonly string _output;
    private readonly string _project;
    private long _version;

    public PreviewOutputFolderTests()
    {
        _output = Path.Combine(_root, "out");
        _project = Directory.CreateDirectory(Path.Combine(_root, "App")).FullName;
        string fixture = Path.Combine(AppContext.BaseDirectory, "CompiledFixture");
        foreach (string file in Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories)) Write(Path.GetRelativePath(fixture, file), File.ReadAllBytes(file));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, byte[] content)
    {
        string path = Path.Combine(_output, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
        return path;
    }

    private PreviewRequest Request() => new(Path.Combine(_project, "Views", "View.xaml"), View, ++_version, 400, 300, Path.Combine(_output, "WpfStudio.PreviewFixture.dll"), _project);

    private static void Drawn(PreviewSnapshot snapshot) =>
        Assert.True(snapshot.Success, string.Join("\n", snapshot.Diagnostics.Select(diagnostic => diagnostic.Message)));

    [Fact]
    public async Task AProjectBuiltBesideItsFolderIsDrawnWithItsOwnTypes()
    {
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        var snapshot = await client.RenderAsync(Request());
        Drawn(snapshot);
        var subject = Assert.Single(snapshot.Nodes, node => node.Name == "Subject");
        var inspection = await client.InspectAsync(new(snapshot.Version, subject.Id));
        Assert.Contains(inspection.Properties, property => property.Name == "Text" && property.Value == "From the shared folder");
    }

    [Fact]
    public async Task WhatTheRunningProgramWritesNeitherReplacesNorStopsThePreview()
    {
        // The program has these open, and lets nobody read them.
        using var log = new FileStream(Write("app.log", [1]), FileMode.Append, FileAccess.Write, FileShare.None);
        using var data = new FileStream(Write("app.db", [1]), FileMode.Append, FileAccess.Write, FileShare.None);
        await using var client = new PreviewClient(PreviewHostUnderTest.ExecutablePath);
        Drawn(await client.RenderAsync(Request()));
        int? first = client.ProcessId;

        log.Write([1, 2, 3]);
        log.Flush(flushToDisk: true);
        data.Write([1, 2, 3]);
        data.Flush(flushToDisk: true);
        Write(Path.Combine("logs", "20261224.txt"), [1]);
        Write("WpfStudio.PreviewFixture.pdb", [1]);
        Drawn(await client.RenderAsync(Request()));
        Assert.Equal(first, client.ProcessId);

        // A file the view could read still counts, whatever it is for.
        Write("settings.json", [1]);
        Drawn(await client.RenderAsync(Request()));
        Assert.NotEqual(first, client.ProcessId);
    }
}
