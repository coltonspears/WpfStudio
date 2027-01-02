namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// Who noticed that a binding doesn't work.
/// </summary>
public enum BindingProblemOrigin
{
    /// <summary>
    /// The XAML was compared with the classes of the project.
    /// </summary>
    Code,

    /// <summary>
    /// The designer drew the file.
    /// </summary>
    Designer,

    /// <summary>
    /// The application runs.
    /// </summary>
    RunningApp
}
