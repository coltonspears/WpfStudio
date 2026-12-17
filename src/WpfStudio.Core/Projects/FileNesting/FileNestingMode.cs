namespace WpfStudio.Core.Projects.FileNesting;

/// <summary>How Solution Explorer puts related files under the file they belong to.</summary>
public enum FileNestingMode
{
    /// <summary>Every file is listed on its own.</summary>
    Off,
    /// <summary>Code-behind, designer, generated, minified and environment files under their main file, as Visual Studio nests them.</summary>
    VisualStudio,
    /// <summary>As Visual Studio does, and partial-class files such as <c>Shell.Tools.cs</c> under <c>Shell.cs</c> as well.</summary>
    WithPartialFiles,
}

/// <summary>The words a menu, a palette entry and a status message use for each <see cref="FileNestingMode"/>.</summary>
public static class FileNestingModes
{
    public static IReadOnlyList<FileNestingMode> All { get; } = [FileNestingMode.Off, FileNestingMode.VisualStudio, FileNestingMode.WithPartialFiles];

    public static string Label(FileNestingMode mode) => mode switch
    {
        FileNestingMode.Off => "Off",
        FileNestingMode.WithPartialFiles => "Also partial-class files",
        _ => "As Visual Studio does",
    };

    public static string Description(FileNestingMode mode) => mode switch
    {
        FileNestingMode.Off => "List every file on its own",
        FileNestingMode.WithPartialFiles => "As Visual Studio does, and Name.Part.cs under Name.cs",
        _ => "Code-behind under XAML, Designer and generated files under their source, appsettings.Development.json under appsettings.json",
    };

    /// <summary>What the status bar says once the mode is chosen.</summary>
    public static string Status(FileNestingMode mode) => mode switch
    {
        FileNestingMode.Off => "Solution Explorer lists every file on its own",
        FileNestingMode.WithPartialFiles => "Solution Explorer nests related files and partial-class files",
        _ => "Solution Explorer nests related files as Visual Studio does",
    };
}
