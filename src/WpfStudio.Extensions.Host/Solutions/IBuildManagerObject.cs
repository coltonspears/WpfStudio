using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Solutions;

/// <summary>
/// The interfaces of the service that builds.
/// </summary>
internal interface IBuildManagerObject : IVsSolutionBuildManager2;
