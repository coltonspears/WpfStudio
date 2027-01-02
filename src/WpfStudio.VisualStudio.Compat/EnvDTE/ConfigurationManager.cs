using System.Collections;

namespace EnvDTE;

/// <summary>
/// The configurations of a project.
/// </summary>
public interface ConfigurationManager : IEnumerable
{
    DTE DTE { get; }

    object Parent { get; }

    Configuration ActiveConfiguration { get; }

    int Count { get; }

    object ConfigurationRowNames { get; }

    object PlatformNames { get; }

    Configuration Item(object index, string Platform = "");

    new IEnumerator GetEnumerator();
}
