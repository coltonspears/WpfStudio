using System.Text;

namespace WpfStudio.Core.Tests.Typing;

/// <summary>
/// The files and keystrokes the typing-path measurements replay: a 20,000-line C# file and a 5,000-line XAML file, both
/// built the same way every run, and single characters typed one after another in the middle of each.
/// </summary>
internal static class TypingWorkload
{
    public const int Keystrokes = 200;
    public const int CSharpLines = 20_000;
    public const int XamlLines = 5_000;

    private static readonly Lazy<string> CSharpText = new(() => BuildCSharp(CSharpLines));
    private static readonly Lazy<string> XamlText = new(() => BuildXaml(XamlLines));

    public static string CSharp => CSharpText.Value;
    public static string Xaml => XamlText.Value;

    /// <summary>C# in the shapes a real file has: usings, documentation comments, properties, methods with nested blocks, strings and comments.</summary>
    public static string BuildCSharp(int lines)
    {
        var text = new StringBuilder(lines * 40);
        int written = 0;
        void Line(string line)
        {
            text.Append(line).Append("\r\n");
            written++;
        }
        Line("using System;");
        Line("using System.Collections.Generic;");
        Line("using System.Linq;");
        Line("");
        Line("namespace Sample.Generated;");
        Line("");
        for (int type = 0; written < lines - 4; type++)
        {
            Line($"/// <summary>Type number {type}, written for the measurements.</summary>");
            Line($"public sealed class Generated{type}");
            Line("{");
            for (int member = 0; member < 12 && written < lines - 4; member++)
            {
                Line($"    /// <summary>Member {member} of type {type}.</summary>");
                Line($"    public int Value{member} {{ get; set; }}");
                Line($"    public string Describe{member}(int count, string name)");
                Line("    {");
                Line("        // Counts what it was given, with a string that has a brace { and a quote \" in it.");
                Line($"        var label = $\"{{name}} has {{count}} items {{{{braces}}}}\";");
                Line("        if (count > 0)");
                Line("        {");
                Line($"            for (int i = 0; i < count; i++) label += i.ToString() + \";\";");
                Line("        }");
                Line("        return label.Length > 3 ? label : '\\''.ToString();");
                Line("    }");
            }
            Line("}");
            Line("");
        }
        while (written < lines) Line("");
        return text.ToString();
    }

    /// <summary>XAML in the shapes a real view has: nested panels, attributes with bindings and markup extensions, comments.</summary>
    public static string BuildXaml(int lines)
    {
        var text = new StringBuilder(lines * 50);
        int written = 0;
        void Line(string line)
        {
            text.Append(line).Append("\r\n");
            written++;
        }
        Line("<UserControl x:Class=\"Sample.Views.GeneratedView\"");
        Line("             xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
        Line("             xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
        Line("    <StackPanel>");
        for (int block = 0; written < lines - 2; block++)
        {
            Line($"        <!-- Block {block} -->");
            Line($"        <Grid x:Name=\"Block{block}\" Margin=\"4\">");
            Line("            <Grid.ColumnDefinitions>");
            Line("                <ColumnDefinition Width=\"Auto\"/>");
            Line("                <ColumnDefinition Width=\"*\"/>");
            Line("            </Grid.ColumnDefinitions>");
            Line($"            <TextBlock Text=\"{{Binding Items[{block}].Name, Mode=OneWay}}\" Style=\"{{StaticResource Caption}}\"/>");
            Line($"            <TextBox Grid.Column=\"1\" Text=\"{{Binding Items[{block}].Value, UpdateSourceTrigger=PropertyChanged}}\"/>");
            Line("        </Grid>");
        }
        while (written < lines - 2) Line("");
        Line("    </StackPanel>");
        Line("</UserControl>");
        return text.ToString();
    }

    /// <summary>
    /// The offset at the end of the first line at or after the middle of <paramref name="text"/> that ends with
    /// <paramref name="ending"/>: a place inside a method body or between elements, where typing is usual.
    /// </summary>
    public static int MiddleAfter(string text, string ending)
    {
        int at = text.IndexOf(ending + "\r\n", text.Length / 2, StringComparison.Ordinal);
        if (at < 0) throw new InvalidOperationException("No such line in the second half of the file.");
        return at + ending.Length;
    }

    /// <summary>
    /// Types <paramref name="typed"/> one character at a time at <paramref name="caret"/>, calling <paramref name="keystroke"/>
    /// with the text before and after each character and the caret before it.
    /// </summary>
    public static string Replay(string text, int caret, string typed, Action<string, string, int, char> keystroke)
    {
        foreach (char c in typed)
        {
            var after = text.Insert(caret, c.ToString());
            keystroke(text, after, caret, c);
            text = after;
            caret++;
        }
        return text;
    }

    /// <summary><see cref="Keystrokes"/> characters of ordinary typing: words, spaces, dots and the odd bracket.</summary>
    public static string Typing(int count = Keystrokes)
    {
        const string sentence = "var total = items.Where(item => item.IsReady).Sum(item => item.Count); ";
        var typed = new StringBuilder(count);
        while (typed.Length < count) typed.Append(sentence);
        return typed.ToString(0, count);
    }

    /// <summary>Bytes the current thread allocated while <paramref name="work"/> ran.</summary>
    public static long Allocated(Action work)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        work();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
