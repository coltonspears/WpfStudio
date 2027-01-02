using Microsoft.VisualStudio;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Goes through a list the way COM does: some at a time.
/// </summary>
/// <typeparam name="T">What is listed.</typeparam>
/// <param name="items">The list.</param>
internal abstract class ListEnumerator<T>(IReadOnlyList<T> items)
{
    /// <summary>
    /// How many have been handed out.
    /// </summary>
    protected int Position { get; set; }

    /// <summary>
    /// Hands out the next ones.
    /// </summary>
    /// <param name="celt">How many are wanted.</param>
    /// <param name="rgelt">Takes them.</param>
    /// <param name="pceltFetched">How many there were.</param>
    /// <returns>S_FALSE when there were fewer.</returns>
    public int Next(uint celt, T[] rgelt, out uint pceltFetched)
    {
        pceltFetched = 0;
        while (pceltFetched < celt && Position < items.Count)
        {
            rgelt[pceltFetched] = items[Position];
            pceltFetched++;
            Position++;
        }

        return pceltFetched == celt ? VSConstants.S_OK : VSConstants.S_FALSE;
    }

    /// <summary>
    /// Leaves some out.
    /// </summary>
    /// <param name="celt">How many.</param>
    /// <returns>S_OK.</returns>
    public int Skip(uint celt)
    {
        Position = (int)Math.Min(items.Count, Position + celt);

        return VSConstants.S_OK;
    }

    /// <summary>
    /// Begins again.
    /// </summary>
    /// <returns>S_OK.</returns>
    public int Reset()
    {
        Position = 0;

        return VSConstants.S_OK;
    }
}
