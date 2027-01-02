namespace EnvDTE;

/// <summary>
/// A named value.
/// </summary>
public interface Property
{
    object Value { get; set; }

    short NumIndices { get; }

    object Application { get; }

    Properties Parent { get; }

    string Name { get; }

    Properties Collection { get; }

    object Object { get; set; }

    DTE DTE { get; }
}
