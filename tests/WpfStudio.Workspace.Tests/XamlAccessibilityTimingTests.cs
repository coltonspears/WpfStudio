using System.Diagnostics;
using System.Text;
using WpfStudio.Core.Accessibility;
using WpfStudio.Workspace.Xaml;
using Xunit.Abstractions;

namespace WpfStudio.Workspace.Tests;

/// <summary>
/// How long the rules take on a file that is already parsed, which is the cost they add to every analysis pass. The times
/// printed are for people. What is asserted are proportions of times taken side by side in one process, because the times
/// themselves differ several times over between machines: a bound in milliseconds failed on a slow one with nothing wrong.
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class XamlAccessibilityTimingTests(ITestOutputHelper output)
{
    /// <summary>
    /// A typical form has a problem in one section out of ten; a dense one has nearly every element wrong, so that most of the
    /// time goes into writing messages. An optimized build takes about 0.4 ms for 300 elements and 5 ms for 3,000. Ten times
    /// the elements take 10 to 14 times as long, and would take a hundred times as long with a rule that looks at every element
    /// for each element. The rules take 3 to 5 times as long as reading the file, in debug and optimized builds alike, so a limit on
    /// that catches one that has become slow without becoming quadratic.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheRulesTakeTimeInProportionToTheFileAndToReadingIt(bool dense)
    {
        var small = new Timing(View(300, dense), 300);
        var large = new Timing(View(3000, dense), 3000);

        // Long enough for the runtime to finish optimizing the code, as it has in a worker that has been running for a while.
        var warming = Stopwatch.StartNew();
        while (warming.ElapsedMilliseconds < 1000) small.Run();
        small.Forget();
        // In turns, so that whatever else the processor is doing meets both sizes alike.
        for (int round = 0; round < 100; round++)
        {
            small.Run();
            small.Run();
            large.Run();
        }

        output.WriteLine($"{(dense ? "Dense" : "Typical")}: {small}; {large}.");
        // The fastest run is the cost of the rules themselves. A median also counts the time this thread waited for a processor
        // that other tests were using, which says nothing about the rules.
        double growth = large.Rules.Min() / small.Rules.Min(), share = large.Rules.Min() / large.Reading.Min();
        output.WriteLine($"Ten times the elements take {growth:0.0} times as long; the rules take {share:0.00} times as long as reading the file.");
        Assert.True(growth < 30, $"Ten times the elements take {growth:0.0} times as long: {small}; {large}.");
        Assert.True(share < 12, $"The rules take {share:0.0} times as long as reading the file: {large}.");
    }

    /// <summary>One file, and how long each run of reading it and of the rules over it took, in milliseconds.</summary>
    private sealed class Timing
    {
        private readonly string _text;
        private readonly int _elements;
        private readonly int _found;

        public Timing(string text, int elements)
        {
            _text = text;
            var parsed = XamlSyntax.Read(text, CancellationToken.None);
            _elements = parsed.Count;
            Assert.InRange(_elements, elements - 10, elements + 10);
            _found = Inspect(parsed);
            Assert.True(_found > 0);
        }

        public List<double> Reading { get; } = [];
        public List<double> Rules { get; } = [];

        public void Run()
        {
            // A fresh parse each time, as every analysis has, so nothing worked out for an earlier run is reused.
            var watch = Stopwatch.StartNew();
            var parsed = XamlSyntax.Read(_text, CancellationToken.None);
            Reading.Add(watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            Inspect(parsed);
            Rules.Add(watch.Elapsed.TotalMilliseconds);
        }

        public void Forget()
        {
            Reading.Clear();
            Rules.Clear();
        }

        public override string ToString() =>
            $"{_elements} elements, {_found} findings, median {Rules.Order().ElementAt(Rules.Count / 2):0.000} ms, fastest {Rules.Min():0.000} ms, slowest {Rules.Max():0.000} ms, reading {Reading.Min():0.000} ms";

        private int Inspect(IReadOnlyList<XamlSyntax.Element> parsed) =>
            XamlAccessibility.Inspect(parsed, _text, new XamlAccessibilityContext(new XamlAccessibilitySettings()), CancellationToken.None).Count();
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
