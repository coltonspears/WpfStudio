namespace WpfStudio.Extensions.Templates;

/// <summary>
/// A file that a template is about to make.
/// </summary>
/// <param name="Template">What the template says about it.</param>
/// <param name="Path">Where it goes.</param>
public sealed record PlannedFile(TemplateFile Template, string Path);
