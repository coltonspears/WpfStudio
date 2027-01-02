using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The interfaces of the solution service. It is a tree too, with the projects in it.
/// </summary>
internal interface ISolutionObject : IVsSolution, IVsSolution2, IVsSolution4, IVsUIHierarchy;
