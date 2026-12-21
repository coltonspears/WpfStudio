using System.Diagnostics;
using System.Text;
using WpfStudio.Core.Accessibility;
using WpfStudio.Workspace.Xaml;
using Xunit.Abstractions;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// How the time the rules take on a file that is already parsed, which is the cost they add to every analysis pass, grows with
/// the file. An optimized build takes about 0.4 ms for 300 elements and 5 ms for 3,000; the times are printed, not asserted.
/// </summary>
public sealed class XamlAccessibilityTimingTests(ITestOutputHelper output)
{
    private const int Small = 300;
    private const int Large = 3000;

    /// <summary>
    /// Ten times the elements take about ten times as long. A rule that looks at every element for each element takes about a
    /// hundred times as long, which is what this catches. Both sizes are timed on the same machine, turn by turn, so the answer
    /// is the same on a fast one and a slow one; a bound in milliseconds failed on a build machine that was merely slow.
    /// </summary>
    /// <param name="dense">A typical form has a problem in one section out of ten; a dense one has nearly every element wrong, so that most of the time goes into writing messages.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TenTimesTheElementsDoNotTakeAHundredTimesAsLong(bool dense)
    {
        var small = View(Small, dense);
        var large = View(Large, dense);
        Assert.InRange(XamlSyntax.Read(small, CancellationToken.None).Count, Small - 10, Small + 10);
        Assert.InRange(XamlSyntax.Read(large, CancellationToken.None).Count, Large - 10, Large + 10);

        // Long enough for the runtime to finish optimizing the code, as it has in a worker that has been running for a while.
        var warming = Stopwatch.StartNew();
        while (warming.ElapsedMilliseconds < 1000)
        {
            Inspect(small);
            Inspect(large);
        }
        var smallRuns = new double[200];
        var largeRuns = new double[200];
        for (int run = 0; run < smallRuns.Length; run++)
        {
            smallRuns[run] = Inspect(small);
            largeRuns[run] = Inspect(large);
        }
        // The fastest run is the cost of the rules themselves. The others also count the time this thread waited for a processor
        // that other tests were using.
        double growth = largeRuns.Min() / smallRuns.Min();
        string times = $"{(dense ? "Dense" : "Typical")}: {Small} elements {Describe(smallRuns)}, {Large} elements {Describe(largeRuns)}, {growth:0.0} times as long";
        output.WriteLine(times);
        Assert.True(growth < 25, times);
    }

    /// <summary>The milliseconds the rules take on a fresh parse, as every analysis has, so nothing worked out for an earlier run is reused.</summary>
    private static double Inspect(string text)
    {
        var parsed = XamlSyntax.Read(text, CancellationToken.None);
        var context = new XamlAccessibilityContext(new XamlAccessibilitySettings());
        var watch = Stopwatch.StartNew();
        int found = XamlAccessibility.Inspect(parsed, text, context, CancellationToken.None).Count();
        double elapsed = watch.Elapsed.TotalMilliseconds;
        Assert.True(found > 0);
        return elapsed;
    }

    private static string Describe(double[] runs)
    {
        double[] sorted = [.. runs.Order()];
        return $"fastest {sorted[0]:0.000} ms, median {sorted[sorted.Length / 2]:0.000} ms, slowest {sorted[^1]:0.000} ms";
    }

    /// <summary>
    /// A form repeated until it has about <paramref name="target"/> elements: inputs, buttons, images, coloured text, mouse
    /// handlers and focus settings, so that every rule has work to do. A typical one is mostly right; a dense one is mostly wrong.
    /// </summary>
    private static string View(int target, bool dense)
    {
        var body = new StringBuilder();
        int count = 3, section = 0;
        while (count < target)
        {
            bool wrong = dense || section % 10 == 9;
            body.Append(wrong ? $"""
                <Border Background="White" Padding="8">
                  <StackPanel>
                    <Label Content="_Name {section}" Target="{"{"}Binding ElementName=name{section}{"}"}"/>
                    <TextBox x:Name="name{section}"/>
                    <TextBox x:Name="unlabelled{section}"/>
                    <Button ToolTip="Delete"><Path Data="M0,0 L1,1"/></Button>
                    <Button Content="_Save {section}"/>
                    <Image Source="logo.png"/>
                    <TextBlock Text="Hint {section}" Foreground="#999999"/>
                    <Border MouseLeftButtonUp="OnOpen{section}"><TextBlock Text="Open"/></Border>
                    <CheckBox Content="Remember" Focusable="False"/>
                  </StackPanel>
                </Border>

                """ : $"""
                <Border Background="White" Padding="8">
                  <StackPanel>
                    <Label Content="_Name" Target="{"{"}Binding ElementName=name{section}{"}"}"/>
                    <TextBox x:Name="name{section}"/>
                    <TextBox x:Name="notes{section}" AutomationProperties.Name="Notes"/>
                    <Button ToolTip="Delete" AutomationProperties.Name="Delete"><Path Data="M0,0 L1,1"/></Button>
                    <Button Content="Save"/>
                    <Image Source="logo.png" AutomationProperties.Name="Logo"/>
                    <TextBlock Text="Hint {section}" Foreground="#595959"/>
                    <Button Click="OnOpen{section}"><TextBlock Text="Open"/></Button>
                    <CheckBox Content="Remember"/>
                  </StackPanel>
                </Border>

                """);
            count += 13;
            section++;
        }
        return $"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
              <ScrollViewer>
                <StackPanel>
            {body}    </StackPanel>
              </ScrollViewer>
            </Window>
            """.ReplaceLineEndings("\n");
    }
}
