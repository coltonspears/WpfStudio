namespace Microsoft.VisualStudio.TemplateWizard;

/// <summary>
/// Thrown by a wizard when the user goes back to the choice of a template.
/// </summary>
public class WizardBackoutException : Exception
{
    /// <summary>
    /// Creates the exception.
    /// </summary>
    public WizardBackoutException()
    {
    }

    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="message">What happened.</param>
    public WizardBackoutException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Creates the exception.
    /// </summary>
    /// <param name="message">What happened.</param>
    /// <param name="innerException">Its cause.</param>
    public WizardBackoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
