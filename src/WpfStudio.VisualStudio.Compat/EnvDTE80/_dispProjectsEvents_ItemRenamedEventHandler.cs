using EnvDTE;

namespace EnvDTE80;

/// <summary>
/// Hears about projects.
/// </summary>
public delegate void _dispProjectsEvents_ItemRenamedEventHandler(Project Project, string OldName);
