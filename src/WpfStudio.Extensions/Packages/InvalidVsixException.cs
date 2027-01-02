namespace WpfStudio.Extensions.Packages;

/// <summary>
/// A file that is not a usable extension package. The message is written for the user.
/// </summary>
public sealed class InvalidVsixException : Exception
{
    /// <summary>
    /// Creates the exception with a message for the user.
    /// </summary>
    public InvalidVsixException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception with a message for the user and the failure behind it.
    /// </summary>
    public InvalidVsixException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
