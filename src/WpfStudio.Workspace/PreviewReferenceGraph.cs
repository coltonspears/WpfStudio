namespace WpfStudio.Workspace;

/// <summary>
/// Asks one MSBuild process about a project and every project it references. Starting MSBuild and reading the SDK's targets takes
/// most of a second, and a process for each project spent that once per project. MSBuild also picks the framework a
/// referenced project with several is built for, which a question about that project alone cannot know.
/// </summary>
/// <remarks>
/// A target of our own does the walking. It is added to each project from outside, through a property MSBuild's common targets
/// import a file from, and writes what a project resolved to a file of that project's own, so a project that cannot be resolved
/// costs only its own answer, and any MSBuild will do, with or without the -getItem switch.
/// </remarks>
internal static class PreviewReferenceGraph
{
    private const string Target = "WpfStudioPreviewReferences";

    // What Select looks at, in the order the fields are written.
    private const string Fields = "%(FullPath)|%(NuGetPackageId)|%(FrameworkReferenceName)|%(FrameworkFile)|%(ExternallyResolved)|%(ReferenceSourceTarget)|%(DestinationSubDirectory)";

    // The first import is the file MSBuild would have read here without us. A project's own answer is written before the projects
    // it references are asked, so that one of those failing does not lose it.
    private const string Targets = $"""
        <Project>
          <PropertyGroup>
            <_WpfStudioCustomTargets>$(MSBuildExtensionsPath)\v$(MSBuildToolsVersion)\Custom.After.Microsoft.Common.targets</_WpfStudioCustomTargets>
          </PropertyGroup>
          <Import Project="$(_WpfStudioCustomTargets)" Condition="Exists('$(_WpfStudioCustomTargets)')" />
          <Target Name="{Target}" DependsOnTargets="ResolveAssemblyReferences;PrepareProjectReferences">
            <WriteLinesToFile File="$(MSBuildThisFileDirectory)$([System.Guid]::NewGuid().ToString('N')).txt" Overwrite="true"
                              Lines="Project|$(MSBuildProjectFullPath);Input|$(ProjectAssetsFile);@(Reference->'Input|%(HintPath)|%(NuGetPackageId)');@(_ResolvedProjectReferencePaths->'Input|%(FullPath)');@(ReferencePath->'ReferencePath|{Fields}');@(ReferenceDependencyPaths->'ReferenceDependencyPaths|{Fields}');@(ReferenceSatellitePaths->'ReferenceSatellitePaths|{Fields}');@(ProjectReference->'ProjectReference|%(FullPath)|%(ReferenceOutputAssembly)')" />
            <ItemGroup>
              <_WpfStudioProject Include="@(_MSBuildProjectReferenceExistent)" Condition="'%(_MSBuildProjectReferenceExistent.ReferenceOutputAssembly)' != 'false'" />
            </ItemGroup>
            <MSBuild Projects="@(_WpfStudioProject)" Targets="{Target}" SkipNonexistentTargets="true" ContinueOnError="true" Condition="'@(_WpfStudioProject)' != ''"
                     Properties="%(_WpfStudioProject.SetConfiguration);%(_WpfStudioProject.SetPlatform);%(_WpfStudioProject.SetTargetFramework)"
                     RemoveProperties="%(_WpfStudioProject.GlobalPropertiesToRemove);%(_WpfStudioProject.UndefineProperties)" />
          </Target>
        </Project>
        """;

    /// <summary>What one project resolved, for one of its frameworks.</summary>
    /// <param name="Inputs">Files the answer depends on whether they exist or not: the restore result, HintPath libraries and the outputs of referenced projects.</param>
    internal sealed record Answer(string Project, PreviewReferenceResolver.Selection Selection, IReadOnlyList<string> Inputs);

    /// <summary>
    /// The answers by project path. A project MSBuild could not resolve is not among them, and none are when <paramref name="projectPath"/> itself is not.
    /// </summary>
    public static async Task<ILookup<string, Answer>> ReadAsync(string projectPath, string configuration, string? framework, string? msbuildPath, CancellationToken cancellationToken)
    {
        if (msbuildPath is not null)
        {
            var answers = await RunAsync(arguments => ProcessRunner.Create(msbuildPath, Path.GetDirectoryName(projectPath)!, arguments), projectPath, configuration, framework, cancellationToken).ConfigureAwait(false);
            if (answers.Contains(projectPath)) return answers;
        }
        return await RunAsync(arguments => ProcessRunner.DotNet(Path.GetDirectoryName(projectPath)!, ["msbuild", .. arguments]), projectPath, configuration, framework, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ILookup<string, Answer>> RunAsync(Func<string[], System.Diagnostics.ProcessStartInfo> start, string projectPath, string configuration, string? framework, CancellationToken cancellationToken)
    {
        var directory = Directory.CreateTempSubdirectory("WpfStudio-References-").FullName;
        try
        {
            var targets = Path.Combine(directory, "references.targets");
            await File.WriteAllTextAsync(targets, Targets, cancellationToken).ConfigureAwait(false);
            // BuildingProject=true makes ResolveAssemblyReferences search for dependencies, as a real build does;
            // BuildProjectReferences=false keeps it from compiling anything.
            var arguments = new List<string>
            {
                projectPath, "-nologo", "-v:q", "-t:" + Target, $"-p:Configuration={configuration}",
                "-p:BuildingProject=true", "-p:BuildProjectReferences=false", "-p:CustomAfterMicrosoftCommonTargets=" + Escape(targets)
            };
            if (!string.IsNullOrWhiteSpace(framework)) arguments.Add($"-p:TargetFramework={framework}");
            // The exit code tells only that something failed somewhere. The files tell which projects were resolved.
            await ProcessRunner.CaptureAsync(start([.. arguments]), cancellationToken).ConfigureAwait(false);
            var answers = new List<Answer>();
            foreach (var file in Directory.EnumerateFiles(directory, "*.txt"))
                if (Parse(await File.ReadAllLinesAsync(file, cancellationToken).ConfigureAwait(false)) is { } answer) answers.Add(answer);
            return answers.ToLookup(answer => answer.Project, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    // A property on the command line ends at a semicolon or a comma, either of which a folder's name can have.
    private static string Escape(string value) => value.Replace("%", "%25", StringComparison.Ordinal).Replace(";", "%3B", StringComparison.Ordinal).Replace(",", "%2C", StringComparison.Ordinal);

    /// <summary>Reads the lines the target writes for one project; null when they are not whole.</summary>
    internal static Answer? Parse(IReadOnlyList<string> lines)
    {
        string? project = null;
        var items = new List<PreviewReferenceResolver.Item>();
        var projects = new List<string>();
        var inputs = new List<string>();
        foreach (var line in lines)
        {
            // No path holds the separator, on Windows.
            var fields = line.Split('|');
            switch (fields)
            {
                case ["Project", { Length: > 0 } path]:
                    project = path;
                    break;
                // The third field is a reference's package. Those are known from the restore result.
                case ["Input", { Length: > 0 } path, .. var rest] when project is not null && rest is [] or [""]:
                    inputs.Add(Path.GetFullPath(path, Path.GetDirectoryName(project)!));
                    break;
                case ["ProjectReference", { Length: > 0 } path, var output]:
                    if (PreviewReferenceResolver.IsFollowed(path, output)) projects.Add(path);
                    break;
                case [var group, var path, var package, var frameworkReference, var frameworkFile, var external, var source, var subdirectory]:
                    items.Add(new(group, path, package, frameworkReference, frameworkFile, external, source, subdirectory));
                    break;
            }
        }
        return project is null ? null : new(project, PreviewReferenceResolver.Select(items, projects), inputs);
    }
}
