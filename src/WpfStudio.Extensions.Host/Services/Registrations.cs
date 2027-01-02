using Microsoft.VisualStudio;

namespace WpfStudio.Extensions.Host.Services;

/// <summary>
/// Those who asked to be told about something, each under the number that they got for it.
/// </summary>
/// <typeparam name="T">What they are told through.</typeparam>
internal sealed class Registrations<T>
    where T : class
{
    private readonly Lock _gate = new();
    private readonly SortedDictionary<uint, T> _items = [];
    private uint _last;

    /// <summary>
    /// Everyone who is to be told, in the order they asked.
    /// </summary>
    public IReadOnlyList<T> Items
    {
        get
        {
            lock (_gate)
            {
                return [.. _items.Values];
            }
        }
    }

    /// <summary>
    /// Adds someone.
    /// </summary>
    /// <param name="item">What they are told through.</param>
    /// <param name="cookie">Their number.</param>
    /// <returns>The result for the extension.</returns>
    public int Add(T? item, out uint cookie)
    {
        if (item is null)
        {
            cookie = 0;

            return VSConstants.E_POINTER;
        }

        lock (_gate)
        {
            _last++;
            cookie = _last;
            _items[cookie] = item;
        }

        return VSConstants.S_OK;
    }

    /// <summary>
    /// Takes someone off again.
    /// </summary>
    /// <param name="cookie">Their number.</param>
    /// <returns>The result for the extension.</returns>
    public int Remove(uint cookie)
    {
        lock (_gate)
        {
            return _items.Remove(cookie) ? VSConstants.S_OK : VSConstants.E_INVALIDARG;
        }
    }
}
