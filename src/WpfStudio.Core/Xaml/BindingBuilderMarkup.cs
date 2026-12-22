using System.Text;

namespace WpfStudio.Core.Xaml;

/// <summary>
/// A <c>{Binding …}</c> markup extension as the binding builder reads and writes it. Every option holds its value as XAML would read it after
/// quotes and backslash escapes are taken away, but with a leading <c>{}</c> kept, so a literal that starts with a brace stays apart from a
/// nested markup extension such as <c>{x:Null}</c> or <c>{StaticResource Key}</c>. Parts the builder does not edit are kept as written in
/// <see cref="Others"/>. <see cref="Write"/> puts the parts in one stable order and writes each in its shortest correct form.
/// </summary>
public sealed record BindingBuilderMarkup
{
    /// <summary>The extension's name as written: <c>Binding</c>, or <c>p:Binding</c> with a prefix.</summary>
    public string Name { get; init; } = "Binding";
    public string? Path { get; init; }
    public string? ElementName { get; init; }
    /// <summary>The nested markup, such as <c>{RelativeSource Self}</c>; <see cref="BindingBuilderRelativeSource"/> reads it.</summary>
    public string? RelativeSource { get; init; }
    public string? Source { get; init; }
    public string? Mode { get; init; }
    public string? UpdateSourceTrigger { get; init; }
    public string? Converter { get; init; }
    public string? ConverterParameter { get; init; }
    /// <summary>As XAML holds it: <c>{}{0:N2}</c> for the format <c>{0:N2}</c>. See <see cref="FormatOf"/> and <see cref="StringFormatValue"/>.</summary>
    public string? StringFormat { get; init; }
    public string? FallbackValue { get; init; }
    public string? TargetNullValue { get; init; }
    public string? Delay { get; init; }
    public string? ValidatesOnDataErrors { get; init; }
    public string? ValidatesOnNotifyDataErrors { get; init; }
    public string? NotifyOnValidationError { get; init; }
    /// <summary>Parts the builder does not edit, exactly as written (<c>IsAsync=True</c>, <c>XPath=…</c>), in their order.</summary>
    public IReadOnlyList<string> Others { get; init; } = [];

    public static readonly IReadOnlyList<string> Modes = ["OneWay", "TwoWay", "OneTime", "OneWayToSource"];
    public static readonly IReadOnlyList<string> UpdateSourceTriggers = ["PropertyChanged", "LostFocus", "Explicit"];

    /// <summary>The binding in <paramref name="text"/> (a whole attribute value, XML entities already decoded); null when it is not one <c>{Binding}</c>.</summary>
    public static BindingBuilderMarkup? Parse(string text)
    {
        if (BindingBuilderExtension.Parse(text) is not { } extension || !IsBindingName(extension.Name)) return null;
        var markup = new BindingBuilderMarkup { Name = extension.Name };
        var others = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var argument in extension.Arguments)
        {
            string value = Logical(argument.Value);
            string? name = argument.Name ?? (seen.Contains("Path") ? null : "Path");
            if (name is null || !seen.Add(name))
            {
                others.Add(argument.Text);
                continue;
            }
            markup = name switch
            {
                "Path" => markup with { Path = value },
                "ElementName" => markup with { ElementName = value },
                "RelativeSource" => markup with { RelativeSource = value },
                "Source" => markup with { Source = value },
                "Mode" => markup with { Mode = Known(value, Modes, "Default") },
                "UpdateSourceTrigger" => markup with { UpdateSourceTrigger = Known(value, UpdateSourceTriggers, "Default") },
                "Converter" => markup with { Converter = value },
                "ConverterParameter" => markup with { ConverterParameter = value },
                "StringFormat" => markup with { StringFormat = value },
                "FallbackValue" => markup with { FallbackValue = value },
                "TargetNullValue" => markup with { TargetNullValue = value },
                "Delay" => markup with { Delay = value },
                "ValidatesOnDataErrors" => markup with { ValidatesOnDataErrors = Boolean(value) },
                "ValidatesOnNotifyDataErrors" => markup with { ValidatesOnNotifyDataErrors = Boolean(value) },
                "NotifyOnValidationError" => markup with { NotifyOnValidationError = Boolean(value) },
                _ => Keep(markup, argument.Text, others),
            };
        }
        return markup with { Others = others };

        static BindingBuilderMarkup Keep(BindingBuilderMarkup markup, string text, List<string> others)
        {
            others.Add(text);
            return markup;
        }
    }

    /// <summary>
    /// The markup in a stable order: the path first (positional unless it names an attached property), then the source, Mode,
    /// UpdateSourceTrigger, the converter and its parameter, StringFormat, FallbackValue, TargetNullValue, Delay, the validation switches and
    /// the parts kept as written. Defaults are left out, and a value is quoted or escaped only when XAML would misread it otherwise.
    /// </summary>
    public string Write()
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(Path)) parts.Add(Path.Contains('(') ? "Path=" + Value(Path) : Value(Path));
        Add("ElementName", ElementName);
        Add("RelativeSource", RelativeSource);
        Add("Source", Source);
        Add("Mode", IsDefault(Mode, "Default") ? null : Mode);
        Add("UpdateSourceTrigger", IsDefault(UpdateSourceTrigger, "Default") ? null : UpdateSourceTrigger);
        Add("Converter", Converter);
        Add("ConverterParameter", ConverterParameter, keepEmpty: true);
        Add("StringFormat", StringFormat);
        Add("FallbackValue", FallbackValue, keepEmpty: true);
        Add("TargetNullValue", TargetNullValue, keepEmpty: true);
        Add("Delay", IsDefault(Delay, "0") ? null : Delay);
        Add("ValidatesOnDataErrors", IsDefault(ValidatesOnDataErrors, "False") ? null : ValidatesOnDataErrors);
        Add("ValidatesOnNotifyDataErrors", IsDefault(ValidatesOnNotifyDataErrors, "True") ? null : ValidatesOnNotifyDataErrors);
        Add("NotifyOnValidationError", IsDefault(NotifyOnValidationError, "False") ? null : NotifyOnValidationError);
        parts.AddRange(Others);
        return parts.Count == 0 ? "{" + Name + "}" : "{" + Name + " " + string.Join(", ", parts) + "}";

        void Add(string name, string? value, bool keepEmpty = false)
        {
            if (value is null || value.Length == 0 && !keepEmpty) return;
            parts.Add(name + "=" + Value(value));
        }
    }

    /// <summary>
    /// How <paramref name="value"/> is written after <c>Name=</c>: a nested markup extension as it is; anything else bare when XAML reads it
    /// back the same, else in single quotes with a backslash before a quote or backslash inside. (A double quote would have to be written
    /// <c>&amp;quot;</c> in the attribute.)
    /// </summary>
    public static string Value(string value)
    {
        if (IsMarkup(value)) return value;
        // A literal that starts with a brace would read as markup: "{}" in front says it is text.
        if (value.StartsWith('{') && !value.StartsWith("{}", StringComparison.Ordinal)) value = "{}" + value;
        if (IsBare(value)) return value;
        var builder = new StringBuilder(value.Length + 4).Append('\'');
        foreach (char c in value)
        {
            if (c is '\'' or '\\') builder.Append('\\');
            builder.Append(c);
        }
        return builder.Append('\'').ToString();
    }

    /// <summary>True for a complete nested markup extension, such as <c>{x:Null}</c> or <c>{StaticResource Key}</c>, but not the <c>{}</c> escape.</summary>
    public static bool IsMarkup(string value) => value.Length > 2 && value[0] == '{' && value[1] != '}' && BindingBuilderExtension.Parse(value) is not null;

    /// <summary>The key of a <c>{StaticResource Key}</c> (or <c>ResourceKey=Key</c>) value; null for anything else.</summary>
    public static string? StaticResourceKey(string? value)
    {
        if (value is null || BindingBuilderExtension.Parse(value) is not { } extension || !IsPresentationName(extension.Name, "StaticResource") || extension.Arguments.Count != 1) return null;
        var argument = extension.Arguments[0];
        if (argument.Name is not (null or "ResourceKey")) return null;
        var key = Logical(argument.Value);
        return key.Length == 0 || IsMarkup(key) ? null : key;
    }

    /// <summary>The value that refers to the resource <paramref name="key"/>, with WPF's namespace spelt <paramref name="prefix"/> (<c>p:</c>, or empty).</summary>
    public static string StaticResource(string key, string prefix = "") => "{" + prefix + "StaticResource " + Value(key) + "}";

    /// <summary>The .NET format string that <see cref="StringFormat"/> holds: <c>{0:N2}</c> for <c>{}{0:N2}</c>; null when it is unset or nested markup.</summary>
    public static string? FormatOf(string? value) => value is null || IsMarkup(value) ? null : value.StartsWith("{}", StringComparison.Ordinal) ? value[2..] : value;

    /// <summary>What <see cref="StringFormat"/> holds for the .NET format string <paramref name="format"/>; null for an empty one.</summary>
    public static string? StringFormatValue(string? format) => string.IsNullOrEmpty(format) ? null : format.StartsWith('{') ? "{}" + format : format;

    /// <summary>The value as XAML reads it, with a leading <c>{}</c> and nested markup kept as they are written.</summary>
    internal static string Logical(string raw)
    {
        raw = raw.Trim();
        if (raw.Length > 0 && raw[0] is '\'' or '"') return Unescape(raw[1..(raw.Length > 1 && raw[^1] == raw[0] ? ^1 : ^0)]);
        return IsMarkup(raw) ? raw : Unescape(raw);
    }

    private static string Unescape(string text)
    {
        if (!text.Contains('\\')) return text;
        var builder = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length) i++;
            builder.Append(text[i]);
        }
        return builder.ToString();
    }

    /// <summary>
    /// Whether the markup extension scanner reads <paramref name="value"/> unquoted as the same text: not empty, no space at either end, no
    /// comma, equals sign, quote or backslash, braces balanced, and a brace at the start only as the <c>{}</c> escape.
    /// </summary>
    private static bool IsBare(string value)
    {
        if (value.Length == 0 || char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1])) return false;
        int depth = 0;
        for (int i = value.StartsWith("{}", StringComparison.Ordinal) ? 2 : 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c is ',' or '=' or '\'' or '"' or '\\') return false;
            if (c == '{')
            {
                if (i == 0) return false;
                depth++;
            }
            else if (c == '}' && --depth < 0) return false;
        }
        return depth == 0;
    }

    private static bool IsBindingName(string name) => IsPresentationName(name, "Binding");

    /// <summary>Whether <paramref name="name"/> is <paramref name="local"/>, bare or with one prefix (<c>p:Binding</c>).</summary>
    internal static bool IsPresentationName(string name, string local) =>
        name == local || name.Length > local.Length + 1 && name.EndsWith(local, StringComparison.Ordinal) && name.IndexOf(':') == name.Length - local.Length - 1;

    private static bool IsDefault(string? value, string defaultValue) => value is null || value.Length == 0 || value.Equals(defaultValue, StringComparison.OrdinalIgnoreCase);

    private static string Known(string value, IReadOnlyList<string> names, string defaultName) =>
        value.Equals(defaultName, StringComparison.OrdinalIgnoreCase) ? defaultName : names.FirstOrDefault(name => name.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? value;

    private static string Boolean(string value) =>
        value.Equals("True", StringComparison.OrdinalIgnoreCase) ? "True" : value.Equals("False", StringComparison.OrdinalIgnoreCase) ? "False" : value;
}

/// <summary>What a <c>RelativeSource</c> asks for, as the builder offers it.</summary>
public enum BindingBuilderRelativeMode { Self, TemplatedParent, FindAncestor }

/// <summary>
/// A <c>{RelativeSource …}</c> the builder can edit: Self, TemplatedParent, or the nearest (or <see cref="AncestorLevel"/>th) ancestor of a type.
/// </summary>
public sealed record BindingBuilderRelativeSource(BindingBuilderRelativeMode Mode, string? AncestorType = null, int AncestorLevel = 1)
{
    /// <summary>The relative source in <paramref name="value"/>; null for one the builder cannot edit, such as PreviousData, which is then kept as written.</summary>
    public static BindingBuilderRelativeSource? Parse(string? value)
    {
        if (value is null || BindingBuilderExtension.Parse(value) is not { } extension || !BindingBuilderMarkup.IsPresentationName(extension.Name, "RelativeSource")) return null;
        string? mode = null, type = null;
        int level = 1;
        foreach (var argument in extension.Arguments)
        {
            var text = BindingBuilderMarkup.Logical(argument.Value);
            switch (argument.Name)
            {
                case null or "Mode" when mode is null:
                    mode = text;
                    break;
                case "AncestorType" when type is null:
                    type = TypeName(text);
                    if (type is null) return null;
                    break;
                case "AncestorLevel" when int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out level) && level >= 1:
                    break;
                default:
                    return null;
            }
        }
        if (mode is null && type is not null || string.Equals(mode, "FindAncestor", StringComparison.OrdinalIgnoreCase))
            return type is null ? null : new(BindingBuilderRelativeMode.FindAncestor, type, level);
        if (type is not null || level != 1) return null;
        return mode?.ToUpperInvariant() switch
        {
            "SELF" => new(BindingBuilderRelativeMode.Self),
            "TEMPLATEDPARENT" => new(BindingBuilderRelativeMode.TemplatedParent),
            _ => null,
        };

        // AncestorType=Grid, or {x:Type Grid} / {x:Type TypeName=Grid}.
        static string? TypeName(string text)
        {
            if (!text.StartsWith('{')) return text.Length > 0 ? text : null;
            if (BindingBuilderExtension.Parse(text) is not { } type || !(type.Name == "Type" || type.Name.EndsWith(":Type", StringComparison.Ordinal)) || type.Arguments.Count != 1
                || type.Arguments[0].Name is not (null or "TypeName")) return null;
            var name = BindingBuilderMarkup.Logical(type.Arguments[0].Value);
            return name.Length > 0 && !name.StartsWith('{') ? name : null;
        }
    }

    /// <summary>
    /// The shortest markup: <c>{RelativeSource Self}</c>, or <c>{RelativeSource AncestorType=Grid, AncestorLevel=2}</c>, whose type implies
    /// FindAncestor; with WPF's namespace spelt <paramref name="prefix"/> (<c>p:</c>, or empty).
    /// </summary>
    public string Write(string prefix = "") => Mode switch
    {
        BindingBuilderRelativeMode.Self => "{" + prefix + "RelativeSource Self}",
        BindingBuilderRelativeMode.TemplatedParent => "{" + prefix + "RelativeSource TemplatedParent}",
        _ => "{" + prefix + "RelativeSource AncestorType=" + BindingBuilderMarkup.Value(AncestorType ?? "") + (AncestorLevel > 1 ? ", AncestorLevel=" + AncestorLevel.ToString(System.Globalization.CultureInfo.InvariantCulture) : "") + "}",
    };
}

/// <summary>
/// The parts of one markup extension, read the way WPF's markup extension scanner reads them: arguments split at top-level commas, a quote
/// only at the start of a value, a backslash escaping the next character, and nested extensions kept whole.
/// </summary>
internal sealed record BindingBuilderExtension(string Name, IReadOnlyList<BindingBuilderExtension.Argument> Arguments)
{
    /// <summary>One argument: <see cref="Name"/> is null for a positional one; <see cref="Value"/> is the raw value; <see cref="Text"/> the whole part.</summary>
    internal sealed record Argument(string? Name, string Value, string Text);

    /// <summary>The extension that is the whole of <paramref name="text"/>, or null when the text is not exactly one complete extension.</summary>
    public static BindingBuilderExtension? Parse(string text)
    {
        int i = 0;
        var extension = Read(text, ref i);
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        return extension is not null && i == text.Length ? extension : null;
    }

    private static BindingBuilderExtension? Read(string text, ref int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i + 1 >= text.Length || text[i] != '{' || text[i + 1] == '}') return null;
        i++;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        int nameStart = i;
        // A type name starts with a letter: "{0:N2}" is a format item, not an extension.
        if (i >= text.Length || !char.IsLetter(text[i]) && text[i] != '_') return null;
        while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is ':' or '.' or '_')) i++;
        string name = text[nameStart..i];
        var arguments = new List<Argument>();
        while (true)
        {
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i >= text.Length) return null;
            if (text[i] == '}')
            {
                i++;
                return new(name, arguments);
            }
            if (arguments.Count > 0)
            {
                if (text[i] != ',') return null;
                i++;
            }
            int partStart = i;
            if (!ReadValue(text, ref i)) return null;
            int afterFirst = i;
            while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
            if (i < text.Length && text[i] == '=')
            {
                string argumentName = text[partStart..afterFirst].Trim();
                if (argumentName.Length == 0 || !argumentName.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or ':')) return null;
                i++;
                int valueStart = i;
                if (!ReadValue(text, ref i)) return null;
                arguments.Add(new(argumentName, text[valueStart..i].Trim(), text[partStart..i].Trim()));
            }
            else
            {
                i = afterFirst;
                string value = text[partStart..i].Trim();
                if (value.Length == 0) return null;
                arguments.Add(new(null, value, value));
            }
        }
    }

    /// <summary>Moves past one value: a quoted string, a nested extension, or bare text up to a comma, '=' or the closing brace.</summary>
    private static bool ReadValue(string text, ref int i)
    {
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i >= text.Length) return false;
        char first = text[i];
        if (first is '\'' or '"')
        {
            for (i++; i < text.Length; i++)
            {
                if (text[i] == '\\')
                {
                    i++;
                    continue;
                }
                if (text[i] == first)
                {
                    i++;
                    return true;
                }
            }
            return false;
        }
        if (first == '{' && i + 1 < text.Length && text[i + 1] != '}')
        {
            int start = i;
            if (Read(text, ref i) is null)
            {
                i = start;
                return false;
            }
            return true;
        }
        int depth = 0;
        for (; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\')
            {
                i++;
                continue;
            }
            if (c == '{') depth++;
            else if (c == '}')
            {
                if (depth == 0) return true;
                depth--;
            }
            else if (depth == 0 && c is ',' or '=') return true;
            else if (c is '\'' or '"') return false;
        }
        return depth == 0;
    }
}
