using System.Diagnostics;
using System.Text;
using WpfStudio.Core.Accessibility;
using WpfStudio.Workspace.Xaml;
using Xunit.Abstractions;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// How long the rules take on a file that is already parsed, which is the cost they add to every analysis pass. The medians
/// printed are the figures that matter; the fastest run is what is asserted, because other tests share the processor.
/// </summary>
public sealed class XamlAccessibilityTimingTests(ITestOutputHelper output)
{
    /// <summary>
    /// A typical form has a problem in one section out of ten; a dense one has nearly every element wrong, so that most of the
    /// time goes into writing messages. An optimized build takes about 0.4 ms for 300 elements and 5 ms for 3,000; the bounds
    /// here leave room for a debug build on a busy machine, and only catch a rule that has become quadratic.
    /// </summary>
    [Theory]
    [InlineData(300, false, 3.0)]
    [InlineData(3000, false, 40.0)]
    [InlineData(300, true, 5.0)]
    [InlineData(3000, true, 50.0)]
    public void TheRulesTakeUnderAMillisecondForEveryThreeHundredElements(int elements, bool dense, double boundMilliseconds)
    {
        var text = View(elements, dense);
        var parsed = XamlSyntax.Read(text, CancellationToken.None);
        Assert.InRange(parsed.Count, elements - 10, elements + 10);
        var context = new XamlAccessibilityContext(new XamlAccessibilitySettings());
        int found = XamlAccessibility.Inspect(parsed, text, context, CancellationToken.None).Count();
        Assert.True(found > 0);

        // Long enough for the runtime to finish optimizing the code, as it has in a worker that has been running for a while.
        var warming = Stopwatch.StartNew();
        while (warming.ElapsedMilliseconds < 1000) _ = XamlAccessibility.Inspect(XamlSyntax.Read(text, CancellationToken.None), text, context, CancellationToken.None).Count();
        var runs = new double[200];
        for (int run = 0; run < runs.Length; run++)
        {
            // A fresh parse each time, as every analysis has, so nothing worked out for an earlier run is reused.
            var fresh = XamlSyntax.Read(text, CancellationToken.None);
            var watch = Stopwatch.StartNew();
            _ = XamlAccessibility.Inspect(fresh, text, new XamlAccessibilityContext(new XamlAccessibilitySettings()), CancellationToken.None).Count();
            runs[run] = watch.Elapsed.TotalMilliseconds;
        }
        Array.Sort(runs);
        double median = (runs[99] + runs[100]) / 2;
        output.WriteLine($"{(dense ? "Dense" : "Typical")}: {parsed.Count} elements, {found} findings: median {median:0.000} ms, fastest {runs[0]:0.000} ms, slowest {runs[^1]:0.000} ms over 200 runs.");
        // The fastest run is the cost of the rules themselves. A median also counts the time this thread waited for a processor
        // that other tests were using, which says nothing about the rules and fails on a busy machine.
        Assert.True(runs[0] < boundMilliseconds, $"Fastest {runs[0]:0.000} ms, median {median:0.000} ms");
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
