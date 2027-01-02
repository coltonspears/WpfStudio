namespace Microsoft.VisualStudio.Extensibility.Commands;

/// <summary>
/// A command that an extension adds.
/// </summary>
public abstract class Command : ExecutableCommandHandler, IVisualStudioContributionClass
{
    protected Command()
        : this(null)
    {
    }

    protected Command(VisualStudioExtensibility extensibility)
        : base(extensibility, "")
    {
    }

    [CompileTimeEvaluation]
    public abstract CommandConfiguration CommandConfiguration { get; }
}
