namespace EnvDTE;

/// <summary>
/// A configuration of a project, such as Debug.
/// </summary>
public interface Configuration
{
    DTE DTE { get; }

    ConfigurationManager Collection { get; }

    string ConfigurationName { get; }

    string PlatformName { get; }

    object Owner { get; }

    Properties Properties { get; }

    bool IsBuildable { get; }

    bool IsRunable { get; }

    bool IsDeployable { get; }
}
