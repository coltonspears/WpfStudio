using System.Text.RegularExpressions;
using WpfStudio.Core.Documents;
using WpfStudio.Core.Wpf.XamlToolbox;

namespace WpfStudio.Core.Wpf;

/// <summary>The templates added with Insert control: window, page, custom control, attached property, behavior and a view model without the toolkit.</summary>
public sealed partial class ScaffoldingService
{
    public const string BehaviorsPackage = "Microsoft.Xaml.Behaviors.Wpf";
    public const string BehaviorsMissing = "A behavior needs the Microsoft.Xaml.Behaviors.Wpf package. Add it to the project in NuGet packages first.";

    private static async Task AddXamlToolboxKindAsync(ScaffoldKind kind, ProjectFileEditor project, ScaffoldProjectContext? context, string rootDirectory,
        string ns, string name, string viewModelName, Action<string, string> add, List<FileChange> changes, CancellationToken token)
    {
        switch (kind)
        {
            case ScaffoldKind.ViewAndPlainViewModel:
                add(name + ".xaml", ScaffoldTemplates.UserControlXaml(ns, name));
                add(name + ".xaml.cs", ScaffoldTemplates.UserControlCode(ns, name));
                add(viewModelName + ".cs", ScaffoldTemplates.PlainViewModel(ns, viewModelName, context?.NullableEnabled ?? project.DeclaresNullable));
                break;
            case ScaffoldKind.Window:
                add(name + ".xaml", ScaffoldTemplates.WindowXaml(ns, name));
                add(name + ".xaml.cs", ScaffoldTemplates.WindowCode(ns, name));
                break;
            case ScaffoldKind.Page:
                add(name + ".xaml", ScaffoldTemplates.PageXaml(ns, name));
                add(name + ".xaml.cs", ScaffoldTemplates.PageCode(ns, name));
                break;
            case ScaffoldKind.CustomControl:
                add(name + ".cs", ScaffoldTemplates.CustomControl(ns, name));
                changes.AddRange(await CustomControlThemeAsync(rootDirectory, ns, name, token));
                break;
            case ScaffoldKind.AttachedProperty:
                add(name + ".cs", ScaffoldTemplates.AttachedProperty(ns, name));
                break;
            case ScaffoldKind.Behavior:
                if (context?.HasBehaviors != true && !project.References(BehaviorsPackage)) throw new InvalidOperationException(BehaviorsMissing);
                add(name + ".cs", ScaffoldTemplates.Behavior(ns, name));
                break;
        }
    }

    /// <summary>
    /// The default style in Themes/Generic.xaml, created or merged into the one there, and the <c>ThemeInfo</c> attribute that
    /// makes WPF look for it: added in a new ThemeInfo.cs when the project has none, switched on when it says <c>None</c>.
    /// </summary>
    private static async Task<IReadOnlyList<FileChange>> CustomControlThemeAsync(string rootDirectory, string ns, string name, CancellationToken token)
    {
        var changes = new List<FileChange>();
        var generic = Path.Combine(rootDirectory, "Themes", "Generic.xaml");
        if (File.Exists(generic))
        {
            var text = await File.ReadAllTextAsync(generic, token);
            var merged = MergeGenericStyle(text, ns, name) ?? throw new InvalidOperationException("Themes/Generic.xaml has no root ResourceDictionary to add the style to. Fix the file, then try again.");
            changes.Add(new(generic, text, merged, $"Add the {name} style to Themes/Generic.xaml"));
        }
        else changes.Add(new(generic, "", ScaffoldTemplates.GenericDictionary(ns, name).Replace("\n", Environment.NewLine), "Create Themes/Generic.xaml"));
        // Reading the project's sources must not hold up the window: the folder can be large.
        var declared = await Task.Run(() => FindThemeInfo(rootDirectory, token), token);
        if (declared is null)
        {
            var path = Path.Combine(rootDirectory, "ThemeInfo.cs");
            if (File.Exists(path)) throw new IOException("ThemeInfo.cs already exists but does not declare the ThemeInfo attribute. Add [assembly: ThemeInfo(ResourceDictionaryLocation.None, ResourceDictionaryLocation.SourceAssembly)] to it, then try again.");
            changes.Add(new(path, "", ScaffoldTemplates.ThemeInfo.Replace("\n", Environment.NewLine), "Create ThemeInfo.cs"));
        }
        else if (EnableGenericThemes(declared.Value.Text) is { } enabled)
            changes.Add(new(declared.Value.Path, declared.Value.Text, enabled, "Look up default styles in Themes/Generic.xaml"));
        return changes;
    }

    /// <summary>
    /// <paramref name="generic"/> with the default style of <paramref name="name"/> added before its closing tag, and an xmlns
    /// prefix for <paramref name="ns"/> declared when it has none. Null when the text has no ResourceDictionary to add to.
    /// </summary>
    public static string? MergeGenericStyle(string generic, string ns, string name)
    {
        if (XamlToolboxNamespaces.Map(generic, ns) is not { } mapping) return null;
        if (generic.Contains($"{{x:Type {mapping.Prefix}:{name}}}", StringComparison.Ordinal)) throw new InvalidOperationException($"Themes/Generic.xaml already has a style for {name}.");
        var text = generic.Insert(mapping.Offset, mapping.Text);
        var close = text.LastIndexOf("</ResourceDictionary>", StringComparison.Ordinal);
        if (close < 0) return null;
        var newline = XamlToolboxInsertion.NewLine(generic);
        var style = ScaffoldTemplates.GenericStyle(mapping.Prefix, name).Replace("\n", newline);
        var lineStart = text.LastIndexOf('\n', Math.Max(0, close - 1)) + 1;
        return text[lineStart..close].Trim().Length == 0 ? text.Insert(lineStart, style) : text.Insert(close, newline + style);
    }

    /// <summary>
    /// The attribute with its generic dictionary location switched from None to the assembly itself, changing only that one
    /// word so comments around it stay; null when it is not None or its arguments cannot be read.
    /// </summary>
    public static string? EnableGenericThemes(string source)
    {
        var code = WithoutComments(source);
        var match = ThemeInfoArguments().Match(code);
        if (!match.Success) return null;
        var generic = match.Groups["generic"];
        if (generic.Value.Split('.')[^1].Trim() != "None") return null;
        var start = generic.Index + generic.Length - "None".Length;
        return source[..start] + "SourceAssembly" + source[(start + "None".Length)..];
    }

    /// <summary>True when <paramref name="source"/> declares an assembly-level ThemeInfo attribute in any spelling.</summary>
    public static bool DeclaresThemeInfo(string source) =>
        source.Contains("ThemeInfo", StringComparison.Ordinal) && ThemeInfoDeclaration().IsMatch(WithoutComments(source));

    /// <summary>The text with every comment replaced by spaces (line breaks kept), so offsets still match; strings are left alone.</summary>
    private static string WithoutComments(string source)
    {
        var chars = source.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] == '"' || chars[i] == '\'')
            {
                var quote = chars[i];
                var verbatim = quote == '"' && i > 0 && chars[i - 1] == '@';
                for (i++; i < chars.Length && chars[i] != quote; i++)
                {
                    if (chars[i] == '\\' && !verbatim) i++;
                    else if (chars[i] == '\n' && !verbatim) break;
                }
                if (verbatim && i + 1 < chars.Length && chars[i + 1] == '"') i++;
                continue;
            }
            if (chars[i] != '/' || i + 1 >= chars.Length) continue;
            if (chars[i + 1] == '/')
                for (; i < chars.Length && chars[i] != '\n' && chars[i] != '\r'; i++) chars[i] = ' ';
            else if (chars[i + 1] == '*')
            {
                var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                end = end < 0 ? chars.Length : end + 2;
                for (; i < end; i++) if (chars[i] is not ('\n' or '\r')) chars[i] = ' ';
                i--;
            }
        }
        return new string(chars);
    }

    /// <summary>The source file that declares the ThemeInfo attribute, skipping build output.</summary>
    private static (string Path, string Text)? FindThemeInfo(string rootDirectory, CancellationToken token)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var path in Directory.EnumerateFiles(rootDirectory, "*.cs", options))
        {
            token.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(rootDirectory, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (relative.Any(part => part.Equals("bin", StringComparison.OrdinalIgnoreCase) || part.Equals("obj", StringComparison.OrdinalIgnoreCase))) continue;
            string text;
            try
            {
                text = File.ReadAllText(path);
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            if (DeclaresThemeInfo(text)) return (path, text);
        }
        return null;
    }

    // Both run on text whose comments are blanked. Any assembly attribute list naming ThemeInfo counts as a declaration.
    private const string ThemeInfoName = @"(?:global\s*::\s*)?(?:System\s*\.\s*Windows\s*\.\s*)?ThemeInfo(?:Attribute)?\s*\(";

    [GeneratedRegex(@"\[\s*assembly\s*:[^\]]*?(?<![\w.])" + ThemeInfoName)]
    private static partial Regex ThemeInfoDeclaration();

    [GeneratedRegex(@"\[\s*assembly\s*:[^\]]*?(?<![\w.])" + ThemeInfoName + @"\s*(?:\w+\s*:\s*)?[\w.\s]+?,\s*(?:\w+\s*:\s*)?(?<generic>\w+(?:\s*\.\s*\w+)*)\s*\)")]
    private static partial Regex ThemeInfoArguments();
}
