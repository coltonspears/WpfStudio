using System.Globalization;

namespace WpfStudio.Core.Xaml;

/// <summary>
/// StringFormat choices and a sample of what one shows. WPF formats a bound value with the target element's Language, which is en-US unless
/// the application sets it, so the sample uses en-US too and says so.
/// </summary>
public static class BindingBuilderFormats
{
    public static readonly IReadOnlyList<string> Presets = ["{0:N2}", "{0:C}", "{0:P0}", "{0:d}", "{0:yyyy-MM-dd}", "{0:HH:mm}"];

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");
    private static readonly DateTime SampleDate = new(2026, 3, 14, 9, 26, 53, DateTimeKind.Unspecified);

    /// <summary>
    /// <paramref name="format"/> applied to a sample value of <paramref name="type"/> (a C# type as the language worker writes it, such as
    /// <c>decimal</c> or <c>DateTime?</c>), or to a number or a date as the format suggests when the type is not known. Empty for no format.
    /// </summary>
    public static string Sample(string? format, string? type)
    {
        if (string.IsNullOrEmpty(format)) return "";
        // WPF reads a format without a placeholder, such as N2, as {0:N2}.
        var effective = format.Contains('{') ? format : "{0:" + format + "}";
        var value = SampleValue(type, format);
        try
        {
            return $"{string.Format(Culture, effective, value)}   ({Describe(value)}, en-US)";
        }
        catch (FormatException)
        {
            return "Not a format .NET can read. Put each placeholder in braces, such as {0:N2}, and write a literal brace as {{ or }}.";
        }
    }

    private static object SampleValue(string? type, string format)
    {
        var specifier = format.Contains(':') ? format[(format.IndexOf(':') + 1)..].TrimEnd('}') : format;
        // A percentage of 1234.5 reads oddly: a fraction shows what P does.
        bool percent = specifier.StartsWith('P') || specifier.StartsWith('p');
        switch (type?.TrimEnd('?'))
        {
            case "decimal" or "Decimal":
                return percent ? 0.256m : 1234.5m;
            case "double" or "Double" or "float" or "Single":
                return percent ? 0.256 : 1234.5;
            case "int" or "Int32" or "long" or "Int64" or "short" or "Int16" or "uint" or "ulong" or "ushort":
                return 1234;
            case "byte" or "Byte" or "sbyte":
                return (byte)42;
            case "DateTime":
                return SampleDate;
            case "DateTimeOffset":
                return new DateTimeOffset(SampleDate, TimeSpan.FromHours(1));
            case "DateOnly":
                return DateOnly.FromDateTime(SampleDate);
            case "TimeOnly":
                return TimeOnly.FromDateTime(SampleDate);
            case "TimeSpan":
                return new TimeSpan(1, 30, 0);
            case "string" or "String":
                return "Text";
            case "bool" or "Boolean":
                return true;
            case "Guid":
                return new Guid("6f9619ff-8b86-d011-b42d-00c04fc964ff");
        }
        // Unknown type: a format that reads like a date gets a date, anything else a number.
        if (specifier is "d" or "D" or "f" or "F" or "g" or "G" or "M" or "m" or "t" or "T" or "y" or "Y" or "s" or "u" or "o" or "O"
            || specifier.Length > 1 && specifier.All(c => "yMdHhmsftzK:-/. ".Contains(c))) return SampleDate;
        return percent ? 0.256 : 1234.5;
    }

    private static string Describe(object value) => value switch
    {
        DateTime date => date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset offset => offset.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TimeOnly time => time.ToString("HH:mm:ss", CultureInfo.InvariantCulture),
        string text => "\"" + text + "\"",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };
}
