using System.Runtime.InteropServices;

namespace Microsoft.VisualStudio.Shell.ServiceBroker;

/// <summary>
/// The name by which packages ask for <see cref="IBrokeredServiceContainer"/>.
/// </summary>
[Guid("893F2DE0-EA58-49C1-ACBA-CE6B16236ABF")]
public interface SVsBrokeredServiceContainer;
