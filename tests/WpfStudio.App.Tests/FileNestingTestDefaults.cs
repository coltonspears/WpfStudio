using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using WpfStudio.App.Features.Workbench;
using WpfStudio.Core.Projects.FileNesting;

namespace WpfStudio.App.Tests;

/// <summary>
/// Every Solution Explorer these tests build nests files the way it did before nesting had modes: by name, partial-class
/// files included. The window tests walk that tree as it was.
/// </summary>
internal static class FileNestingTestDefaults
{
    [ModuleInitializer]
    [SuppressMessage("Usage", "CA2255:The 'ModuleInitializer' attribute should not be used in libraries", Justification = "A test assembly: the default must be in place before any test builds an explorer.")]
    internal static void KeepTheTreeTestsWereWrittenAgainst() => SolutionExplorerViewModel.DefaultNestingMode = FileNestingMode.WithPartialFiles;
}
