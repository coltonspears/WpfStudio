using System.Globalization;

namespace WpfStudio.Core.EditorConfig;

/// <summary>A property's value and the <c>.editorconfig</c> file that set it last.</summary>
public readonly record struct EditorConfigValue(string Value, string Source);

/// <summary>
/// The properties every <c>.editorconfig</c> that applies to one file gives it, after the cascade: files nearer the file
/// win over those above, and later sections win over earlier ones. <c>unset</c> removes a property. The typed readers
/// return null when the file does not say, so the caller's own setting applies.
/// </summary>
public sealed class EditorConfigProperties
{
    private readonly Dictionary<string, EditorConfigValue> _values;

    public EditorConfigProperties(IReadOnlyDictionary<string, EditorConfigValue> values) => _values = new(values, StringComparer.OrdinalIgnoreCase);

    public static EditorConfigProperties Empty { get; } = new(new Dictionary<string, EditorConfigValue>());

    public IReadOnlyDictionary<string, EditorConfigValue> Values => _values;
    public bool IsEmpty => _values.Count == 0;

    public string? this[string key] => _values.TryGetValue(key, out var value) ? value.Value : null;
    public string? SourceOf(string key) => _values.TryGetValue(key, out var value) ? value.Source : null;

    /// <summary>True for tabs, false for spaces, null when <c>indent_style</c> is not set.</summary>
    public bool? UseTabs => Lower("indent_style") switch { "tab" => true, "space" => false, _ => null };

    /// <summary>
    /// Columns per indentation level. <c>indent_size = tab</c> means the tab width; with tab indentation and no size, the
    /// tab width is the size too.
    /// </summary>
    public int? IndentSize
    {
        get
        {
            var size = Lower("indent_size");
            if (size == "tab" || size is null && UseTabs == true) return Number("tab_width");
            return Number("indent_size");
        }
    }

    /// <summary>Columns a tab character takes; the indentation size when <c>tab_width</c> is not set.</summary>
    public int? TabWidth => Number("tab_width") ?? (Lower("indent_size") == "tab" ? null : Number("indent_size"));

    /// <summary>"\n", "\r\n" or "\r", or null when <c>end_of_line</c> is not set.</summary>
    public string? EndOfLine => Lower("end_of_line") switch { "lf" => "\n", "crlf" => "\r\n", "cr" => "\r", _ => null };

    public bool? InsertFinalNewline => Boolean("insert_final_newline");
    public bool? TrimTrailingWhitespace => Boolean("trim_trailing_whitespace");
    /// <summary>latin1, utf-8, utf-8-bom, utf-16be or utf-16le; null when not set or not one of those.</summary>
    public string? Charset => Lower("charset") is "latin1" or "utf-8" or "utf-8-bom" or "utf-16be" or "utf-16le" ? Lower("charset") : null;
    /// <summary>The column the guide is drawn at; <c>off</c> and other words give null.</summary>
    public int? MaxLineLength => Number("max_line_length");
    /// <summary><c>generated_code = true</c>: tools leave the file alone.</summary>
    public bool IsGeneratedCode => Boolean("generated_code") == true;

    /// <summary>The <c>.editorconfig</c> that decided how this file is indented, or null when none did.</summary>
    public string? IndentationSource => SourceOf("indent_style") ?? SourceOf("indent_size") ?? SourceOf("tab_width");

    private string? Lower(string key) => this[key]?.Trim().ToLowerInvariant();

    private bool? Boolean(string key) => Lower(key) switch { "true" => true, "false" => false, _ => null };

    private int? Number(string key) =>
        int.TryParse(this[key], NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and <= 1000 ? number : null;
}
