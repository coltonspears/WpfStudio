namespace Microsoft.VisualStudio.Extensibility.Hosting;

/// <summary>
/// The Output window.
/// </summary>
internal interface IOutputServices
{
    void Write(string channel, string text);
}
