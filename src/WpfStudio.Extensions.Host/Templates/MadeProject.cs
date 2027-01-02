using WpfStudio.Extensions.Templates;

namespace WpfStudio.Extensions.Host.Templates;

/// <summary>
/// A project whose files are written, but that isn't in the solution yet.
/// </summary>
/// <param name="Path">The project file.</param>
/// <param name="Files">The other files.</param>
/// <param name="Wizards">The template's wizards.</param>
internal sealed record MadeProject(string Path, IReadOnlyList<PlannedFile> Files, WizardRun Wizards);
