using System.Collections.Immutable;
using WpfStudio.Extensions.Host.Services;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// Keeps the helpers with code that extensions made for WpfStudio have added.
/// </summary>
public sealed class CodeHelperTable : ICodeHelperTable
{
    private ImmutableList<object> _helpers = [];

    /// <inheritdoc/>
    public IDisposable Add(object helper)
    {
        ImmutableInterlocked.Update(ref _helpers, helpers => helpers.Add(helper));

        return new OnDispose(() => ImmutableInterlocked.Update(ref _helpers, helpers => helpers.Remove(helper)));
    }

    /// <inheritdoc/>
    public IEnumerable<T> After<T>(IEnumerable<T> others)
    {
        foreach (var other in others)
        {
            yield return other;
        }

        foreach (var helper in _helpers.OfType<T>())
        {
            yield return helper;
        }
    }
}
