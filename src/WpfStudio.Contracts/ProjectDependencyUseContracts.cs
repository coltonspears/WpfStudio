namespace WpfStudio.Contracts;

/// <summary>
/// Asks which of a project's references its code and XAML use. <paramref name="Overlays"/> are open XAML documents, whose
/// unsaved text stands in for their files. <paramref name="Configuration"/> is the one the workspace was loaded with (Debug when
/// null); a project with several target frameworks is evaluated with it, per framework, to list each framework's XAML.
/// </summary>
public sealed record ProjectDependencyUseRequest(string ProjectPath, IReadOnlyList<XamlDocumentOverlay>? Overlays = null, string? Configuration = null);

/// <summary>
/// One answer per compilation of the project: a project with several target frameworks is compiled once for each. With no
/// compilations, <paramref name="Status"/> says why.
/// </summary>
public sealed record ProjectDependencyUseResult(IReadOnlyList<ProjectDependencyCompilationUse> Compilations, string? Status = null);

/// <summary>
/// What one compilation of a project uses. <paramref name="TargetFramework"/> is null for a project with one framework.
/// With <paramref name="ErrorCount"/> above zero the compiler cannot say what is used, and <paramref name="References"/> is empty.
/// <paramref name="XamlProblem"/> says why the project's XAML could not be read, which leaves its use of references unknown.
/// </summary>
public sealed record ProjectDependencyCompilationUse(string ProjectPath, string? TargetFramework, string Language, int ErrorCount, string? FirstError,
    IReadOnlyList<ProjectDependencyReferenceUse> References, int XamlFiles = 0, string? XamlProblem = null);

/// <summary>
/// A reference the compiler was given. <paramref name="Path"/> is the assembly file, or null for another project of the solution,
/// which <paramref name="ProjectPath"/> then names. <paramref name="Used"/> is the compiler's own answer; <paramref name="InXaml"/>
/// means XAML names the assembly or one of its XAML namespaces.
/// </summary>
public sealed record ProjectDependencyReferenceUse(string? Path, string? ProjectPath, string AssemblyName, bool Used, bool InXaml = false);
