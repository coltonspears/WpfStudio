using System.Text.RegularExpressions;
using WpfStudio.Contracts;
using WpfStudio.Extensibility.Languages.Lenses;

namespace WpfStudio.App.Controls.Editor.Help;

/// <summary>
/// Describes the declarations of a C# file to extensions. The language worker only tells where they are and how they are called, and
/// the rest stands in the text.
/// </summary>
internal static partial class CodeElements
{
    /// <summary>
    /// Describes declarations.
    /// </summary>
    /// <param name="text">The file.</param>
    /// <param name="entries">The declarations, in the order of the text.</param>
    public static IReadOnlyList<CodeElement> Find(string text, IReadOnlyList<CodeLensEntry> entries)
    {
        var lines = LineStarts(text);
        Stack<CodeElement> around = [];
        List<CodeElement> found = [];
        foreach (var entry in entries)
        {
            var start = lines[Math.Clamp(entry.StartLine, 1, lines.Count) - 1];
            var end = entry.EndLine < lines.Count ? lines[Math.Max(entry.EndLine, entry.StartLine)] : text.Length;
            while (around.TryPeek(out var outer) && outer.Start + outer.Length <= entry.Position)
            {
                around.Pop();
            }

            var type = around.TryPeek(out var container) ? container.Description : "";
            var name = type.Length == 0 ? entry.Name : $"{type}.{entry.Name}";
            var element = new CodeElement(start, Math.Max(0, end - start), name, KindOf(text, start, entry, type));
            found.Add(element);
            if (element.Kind is CodeElementKind.Class or CodeElementKind.Interface or CodeElementKind.Struct or CodeElementKind.Enum)
            {
                around.Push(element);
            }
        }

        return found;
    }

    private static CodeElementKind KindOf(string text, int start, CodeLensEntry entry, string type)
    {
        var position = Math.Clamp(entry.Position, start, text.Length);
        var before = TypeWord().Matches(text[start..position]).LastOrDefault()?.Value ?? "";
        var after = text.AsSpan(Math.Min(position + entry.Name.Length, text.Length)).TrimStart();

        return before switch
        {
            "class" or "record"                                                  => CodeElementKind.Class,
            "interface"                                                          => CodeElementKind.Interface,
            "struct"                                                             => CodeElementKind.Struct,
            "enum"                                                               => CodeElementKind.Enum,
            "event"                                                              => CodeElementKind.Event,
            "delegate"                                                           => CodeElementKind.Other,
            _ when after.StartsWith("(") && type.Split('.').Last() == entry.Name => CodeElementKind.Constructor,
            _ when after.StartsWith("(") || after.StartsWith("<")                => CodeElementKind.Method,
            _ when after.StartsWith("{") || after.StartsWith("=>")               => CodeElementKind.Property,
            _ when after.StartsWith("=") || after.StartsWith(";")                => CodeElementKind.Field,
            _                                                                    => CodeElementKind.Other
        };
    }

    private static List<int> LineStarts(string text)
    {
        List<int> starts = [0];
        for (var index = text.IndexOf('\n'); index >= 0; index = text.IndexOf('\n', index + 1))
        {
            starts.Add(index + 1);
        }

        return starts;
    }

    [GeneratedRegex(@"\b(class|record|interface|struct|enum|event|delegate)\b")]
    private static partial Regex TypeWord();
}
