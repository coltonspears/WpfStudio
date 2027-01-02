namespace EnvDTE;

/// <summary>
/// A class or member.
/// </summary>
public interface CodeElement
{
    DTE DTE { get; }

    CodeElements Collection { get; }

    string Name { get; set; }

    string FullName { get; }

    ProjectItem ProjectItem { get; }

    vsCMElement Kind { get; }

    string Language { get; }

    CodeElements Children { get; }

    TextPoint StartPoint { get; }

    TextPoint EndPoint { get; }
}
