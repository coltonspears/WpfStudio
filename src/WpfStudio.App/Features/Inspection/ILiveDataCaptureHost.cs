using WpfStudio.Contracts;

namespace WpfStudio.App.Features.Inspection;

/// <summary>
/// A view that captured data can be declared on: its XAML file, its project, the design data file it already reads (if
/// any) and the file the capture writes by default.
/// </summary>
public sealed record LiveDataCaptureTarget(string ViewType, string ViewPath, string ProjectPath, string? ProjectAssembly, string? ExistingSource, string DefaultDataPath)
{
    public string ProjectDirectory => System.IO.Path.GetDirectoryName(ProjectPath)!;
    public string Label => System.IO.Path.GetFileName(ViewPath) + "  ·  " + ViewType[(ViewType.LastIndexOf('.') + 1)..];
}

/// <summary>What came of saving captured data: whether the reviewed change was applied, and what to tell the user.</summary>
public sealed record LiveDataSaveOutcome(bool Applied, string Status);

/// <summary>
/// What capturing live data as preview data needs from the shell: the solution's views and projects, the change review, and
/// the designer. Implemented by the same owner as <see cref="IInspectionRequestHost"/>.
/// </summary>
public interface ILiveDataCaptureHost
{
    /// <summary>
    /// The views among <paramref name="viewTypes"/> (innermost first) that have a XAML file in the open solution, in the same
    /// order, with where their data goes by default; or why there are none.
    /// </summary>
    Task<(IReadOnlyList<LiveDataCaptureTarget> Targets, string? Problem)> FindLiveDataTargetsAsync(IReadOnlyList<string> viewTypes, string? rootType, CancellationToken cancellationToken);
    /// <summary>Reviews writing <paramref name="file"/> to <paramref name="dataPath"/>, listing it in the project and declaring it on the view; saves the data and project files once applied.</summary>
    Task<LiveDataSaveOutcome> SaveLiveDataAsync(LiveDataCaptureTarget target, string dataPath, LiveDataWriteResult file, CancellationToken cancellationToken);
    /// <summary>Opens the view in the designer, which draws it with the data it now declares.</summary>
    Task<string?> OpenLiveDataInDesignerAsync(string viewPath);
}
