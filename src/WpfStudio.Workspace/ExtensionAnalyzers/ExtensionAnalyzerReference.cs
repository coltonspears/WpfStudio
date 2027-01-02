using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Diagnostics;

namespace WpfStudio.Workspace.ExtensionAnalyzers;

/// <summary>
/// A library of an extension, with its analyzers, its fixes and its refactorings. Source generators in it stay off, because what they
/// add would be missing from a build.
/// </summary>
/// <param name="path">The library's file.</param>
internal sealed class ExtensionAnalyzerReference(string path) : AnalyzerReference
{
    private readonly AnalyzerFileReference _file = new(path, SolutionCache.AnalyzerLoader.Instance);
    private readonly Lazy<Providers> _providers = new(() => Providers.Read(path));

    /// <inheritdoc/>
    public override string FullPath => path;

    /// <inheritdoc/>
    public override object Id => _file.Id;

    /// <inheritdoc/>
    public override string Display => _file.Display;

    /// <summary>
    /// The refactorings it has for C#.
    /// </summary>
    public IReadOnlyList<CodeRefactoringProvider> Refactorings => _providers.Value.Refactorings;

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzers(string language) => _file.GetAnalyzers(language);

    /// <inheritdoc/>
    public override ImmutableArray<DiagnosticAnalyzer> GetAnalyzersForAllLanguages() => _file.GetAnalyzersForAllLanguages();

    /// <summary>
    /// The fixes it has for a problem in C#.
    /// </summary>
    /// <param name="id">The problem's id, such as <c>CA1822</c>.</param>
    public IEnumerable<CodeFixProvider> FixesFor(string id) => _providers.Value.Fixes.Where(fix => fix.FixableDiagnosticIds.Contains(id));

    private sealed record Providers(IReadOnlyList<CodeFixProvider> Fixes, IReadOnlyList<CodeRefactoringProvider> Refactorings)
    {
        public static Providers Read(string path)
        {
            var types = ReadTypes(path);

            return new Providers(
                Create<CodeFixProvider>(types.Where(type => type.GetCustomAttribute<ExportCodeFixProviderAttribute>()?.Languages.Contains(LanguageNames.CSharp) == true)),
                Create<CodeRefactoringProvider>(types.Where(type => type.GetCustomAttribute<ExportCodeRefactoringProviderAttribute>()?.Languages.Contains(LanguageNames.CSharp) == true)));
        }

        private static List<Type> ReadTypes(string path)
        {
            try
            {
                return [.. SolutionCache.AnalyzerLoader.Instance.LoadFromPath(path).GetTypes()];
            }
            catch (ReflectionTypeLoadException error)
            {
                // Parts for Visual Studio's window can be in the same library, and nothing of that window is in this process.
                return [.. error.Types.OfType<Type>()];
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException)
            {
                Console.Error.WriteLine($"{path} can't be read: {error.Message}");

                return [];
            }
        }

        private static List<T> Create<T>(IEnumerable<Type> types)
            where T : class =>
            [.. types.Select(CodeActionCatalog.Create<T>).OfType<T>()];
    }
}
