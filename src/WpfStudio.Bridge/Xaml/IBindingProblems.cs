namespace WpfStudio.Bridge.Xaml;

/// <summary>
/// The bindings that don't work.
/// </summary>
public interface IBindingProblems : IStudioFeature
{
    /// <summary>
    /// Lists those that are known now: from reading the XAML of the solution, from the designer and from the running application.
    /// </summary>
    /// <param name="cancellationToken">Stops it.</param>
    Task<IReadOnlyList<BindingProblem>> FindAsync(CancellationToken cancellationToken = default);
}
