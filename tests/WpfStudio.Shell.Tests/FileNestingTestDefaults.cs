using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.Shell.Tests;

/// <summary>
/// Every Solution Explorer these tests build nests files the way it did before nesting had modes: by name, partial-class
/// files included. Tests elsewhere walk that tree as it was; a test about nesting sets the mode it is about.
/// </summary>
internal static class FileNestingTestDefaults
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "A test assembly: the default must be in place before any test builds an explorer.")]
    internal static void KeepTheTreeTestsWereWrittenAgainst() => SolutionExplorerViewModel.DefaultNestingMode = FileNestingMode.WithPartialFiles;
}
