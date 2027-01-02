namespace Microsoft.ServiceHub.Framework;

/// <summary>
/// A service couldn't be made.
/// </summary>
public class ServiceCompositionException : Exception
{
    public ServiceCompositionException()
    {
    }

    public ServiceCompositionException(string message)
        : base(message)
    {
    }

    public ServiceCompositionException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
