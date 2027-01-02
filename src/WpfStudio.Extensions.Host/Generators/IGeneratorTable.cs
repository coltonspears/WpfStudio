using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Generators;

/// <summary>
/// The custom tools that extensions bring.
/// </summary>
internal interface IGeneratorTable
{
    /// <summary>
    /// The tools for files of a project.
    /// </summary>
    /// <param name="project">The project file.</param>
    /// <returns>Their names, in order.</returns>
    IReadOnlyList<string> NamesFor(string project);

    /// <summary>
    /// Makes a tool ready to run.
    /// </summary>
    /// <param name="name">The tool's name.</param>
    /// <param name="project">The project file.</param>
    /// <returns>The tool, or null when no extension has it.</returns>
    IVsSingleFileGenerator? Create(string name, string project);
}
