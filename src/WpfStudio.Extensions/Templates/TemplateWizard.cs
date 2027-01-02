namespace WpfStudio.Extensions.Templates;

/// <summary>
/// A class of an extension that takes part when a template is used.
/// </summary>
/// <param name="Assembly">The library's full name.</param>
/// <param name="ClassName">The class.</param>
public sealed record TemplateWizard(string Assembly, string ClassName);
