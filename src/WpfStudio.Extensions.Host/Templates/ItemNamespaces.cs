namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// The namespaces that a new item can use.
/// </summary>
/// <param name="Folder">The namespace of the folder that it goes to.</param>
/// <param name="Project">The namespace of the project.</param>
internal sealed record ItemNamespaces(string Folder, string Project);
