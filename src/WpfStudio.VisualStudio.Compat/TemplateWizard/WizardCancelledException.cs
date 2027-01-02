namespace Microsoft.VisualStudio.TemplateWizard;

/// <summary>
/// Thrown by a wizard when the user calls it off.
/// </summary>
public class WizardCancelledException : Exception
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    public WizardCancelledException()
    {
    }

    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="message">What happened.</param>
    public WizardCancelledException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="message">What happened.</param>
    /// <param name="innerException">Its cause.</param>
    public WizardCancelledException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
