using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Finds the name of a colour that an extension knows by its number.
/// </summary>
internal static class ColorNumbers
{
    private const string Prefix = "VSCOLOR_";

    private static readonly Lazy<Dictionary<int, string>> Names = new(ReadNames);

    /// <summary>
    /// The name without "Key", or null for an unknown number.
    /// </summary>
    public static string NameOf(int number)
    {
        return Names.Value.GetValueOrDefault(number);
    }

    /// <summary>
    /// The number of a colour, or 0 when it has none.
    /// </summary>
    public static int NumberOf(string key, string prefix)
    {
        return key is not null && key.StartsWith(prefix, StringComparison.Ordinal)
            ? Names.Value.FirstOrDefault(pair => pair.Value == key[prefix.Length..]).Key
            : 0;
    }

    // The same colour is VSCOLOR_TOOLWINDOW_TEXT as a number and ToolWindowTextKey as a resource.
    private static Dictionary<int, string> ReadNames()
    {
        var resources = typeof(VsColors)
            .GetProperties()
            .Select(property => property.Name[..^"Key".Length])
            .ToDictionary(name => name, StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<int, string>();
        foreach (var list in new[] { typeof(__VSSYSCOLOREX), typeof(__VSSYSCOLOREX2), typeof(__VSSYSCOLOREX3) })
        {
            foreach (var member in Enum.GetNames(list))
            {
                var plain = member[Prefix.Length..].Replace("_", "");
                if (resources.TryGetValue(plain, out var name))
                {
                    names[(int)Enum.Parse(list, member)] = name;
                }
            }
        }

        return names;
    }
}
