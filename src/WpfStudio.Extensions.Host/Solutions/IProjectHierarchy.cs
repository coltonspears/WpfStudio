using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// Everything that a project, or the solution itself, can be asked for.
/// </summary>
internal interface IProjectHierarchy : IVsUIHierarchy, IVsProject2, IVsBuildPropertyStorage;
