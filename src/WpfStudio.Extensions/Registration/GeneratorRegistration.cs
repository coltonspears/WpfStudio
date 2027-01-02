namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A custom tool that writes a file from another one each time that one is saved.
/// </summary>
/// <param name="Name">The name written in the project, such as <c>MyGenerator</c>.</param>
/// <param name="ProjectType">The kind of project it is for.</param>
/// <param name="ClassId">The GUID of its class.</param>
/// <param name="Description">What it is called for people.</param>
public sealed record GeneratorRegistration(string Name, Guid ProjectType, Guid ClassId, string Description);
