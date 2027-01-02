using System.IO;
using Microsoft.VisualStudio.Shell.Interop;

namespace Microsoft.VisualStudio.Shell;

/// <summary>
/// Small helpers for file names and projects.
/// </summary>
public static class PackageUtilities
{
    public static bool ContainsInvalidFileNameChars(string name)
    {
        return name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0;
    }

    public static bool IsFileNameInvalid(string fileName)
    {
        return string.IsNullOrWhiteSpace(fileName) || ContainsInvalidFileNameChars(fileName);
    }

    public static void EnsureOutputPath(string path)
    {
        Directory.CreateDirectory(path);
    }

    public static string MakeRelative(string filename, string filename2)
    {
        // The first name is a file, or a folder that ends in a backslash. The way starts at its folder either way.
        return Path.GetRelativePath(Path.GetDirectoryName(filename) ?? filename, filename2);
    }

    public static string TrimPrefix(string value, string prefix, StringComparison comparisonType)
    {
        return value.StartsWith(prefix, comparisonType) ? value[prefix.Length..] : value;
    }

    public static string TrimSuffix(string value, string suffix, StringComparison comparisonType)
    {
        return value.EndsWith(suffix, comparisonType) ? value[..^suffix.Length] : value;
    }

    public static bool IsCapabilityMatch(string capabilities, string capabilityAppliesToExpression)
    {
        var words = capabilities.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);

        // A plus means the same as an ampersand in these expressions.
        return BooleanExpression.Holds(capabilityAppliesToExpression.Replace('+', '&'), word => words.Contains(word, StringComparer.OrdinalIgnoreCase));
    }

    public static bool IsCapabilityMatch(this IVsHierarchy project, string capabilityAppliesToExpression)
    {
        var result = project.GetProperty(VSConstants.VSITEMID_ROOT, (int)__VSHPROPID5.VSHPROPID_ProjectCapabilities, out var capabilities);

        return ErrorHandler.Succeeded(result) && IsCapabilityMatch(capabilities as string ?? string.Empty, capabilityAppliesToExpression);
    }
}
