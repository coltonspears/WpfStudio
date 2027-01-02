namespace WpfStudio.Core.Projects;

/// <summary>
/// The program that makes another file from a file whenever it is saved, as a project names it.
/// </summary>
/// <param name="Tool">The program's name, such as <c>TextTemplatingFileGenerator</c>.</param>
/// <param name="Namespace">The namespace that the project asks for, or null for the one of the folder.</param>
/// <param name="LastOutput">The name of the file that it made, or null when it has never run.</param>
public sealed record CustomToolItem(string Tool, string? Namespace, string? LastOutput);
