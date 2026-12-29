using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace WpfStudio.App.Services;

/// <summary>The spell checkers that Windows has for its installed languages (spellcheck.h). Used from thread pool threads only.</summary>
internal static class WindowsSpelling
{
    private static readonly Guid FactoryClass = new("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");

    /// <summary>One checker for each installed variety of the given languages ("en" gives en-US, en-GB and the others). Empty where Windows has none.</summary>
    public static IReadOnlyList<ISpellChecker> Open(IReadOnlyCollection<string> languages)
    {
        if (Type.GetTypeFromCLSID(FactoryClass) is not { } type || Activator.CreateInstance(type) is not ISpellCheckerFactory factory) return [];
        // Windows' own language comes first: the corrections of the first one are offered first.
        return [.. Strings(factory.SupportedLanguages()).Where(tag => languages.Contains(tag.Split('-')[0], StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(tag => tag.Equals(CultureInfo.CurrentUICulture.Name, StringComparison.OrdinalIgnoreCase)).Select(factory.CreateSpellChecker)];
    }

    public static IEnumerable<string> Strings(IEnumString list)
    {
        var next = new string[1];
        while (list.Next(1, next, IntPtr.Zero) == 0) yield return next[0];
    }

    /// <summary>The places in the text that the checker does not know.</summary>
    public static IEnumerable<(int Start, int Length)> Errors(ISpellChecker checker, string text)
    {
        var errors = checker.Check(text);
        while (errors.Next(out var error) == 0 && error is not null) yield return ((int)error.StartIndex(), (int)error.Length());
    }
}

[ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISpellCheckerFactory
{
    [return: MarshalAs(UnmanagedType.Interface)]
    IEnumString SupportedLanguages();
    [return: MarshalAs(UnmanagedType.Bool)]
    bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
    [return: MarshalAs(UnmanagedType.Interface)]
    ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string languageTag);
}

[ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISpellChecker
{
    [return: MarshalAs(UnmanagedType.LPWStr)]
    string LanguageTag();
    [return: MarshalAs(UnmanagedType.Interface)]
    IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
    [return: MarshalAs(UnmanagedType.Interface)]
    IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
}

[ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumSpellingError
{
    [PreserveSig]
    int Next([MarshalAs(UnmanagedType.Interface)] out ISpellingError? value);
}

[ComImport, Guid("B7C82D61-FBE8-4B47-9B27-6C0D2E0DE0A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISpellingError
{
    uint StartIndex();
    uint Length();
}
