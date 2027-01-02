using Microsoft.VisualStudio.Shell.Interop;

namespace WpfStudio.Extensions.Host.Documents;

/// <summary>
/// The interfaces of the running document table.
/// </summary>
internal interface IDocumentTableObject : IVsRunningDocumentTable, IVsRunningDocumentTable4;
