using System.Collections;

namespace WpfStudio.Extensions.Host.Automation;

/// <summary>
/// A collection of the automation model: counts from 1 and is asked by number or by name.
/// </summary>
/// <typeparam name="T">What it holds.</typeparam>
/// <param name="automation">The model.</param>
internal abstract class AutomationList<T>(IAutomation automation) : AutomationObject(automation)
    where T : class
{
    /// <summary>
    /// How many there are.
    /// </summary>
    public int Count => Items.Count;

    /// <summary>
    /// What it holds now.
    /// </summary>
    protected abstract IReadOnlyList<T> Items { get; }

    /// <summary>
    /// One of them.
    /// </summary>
    /// <param name="index">Its number from 1, or its name.</param>
    /// <returns>The object.</returns>
    public T Item(object index)
    {
        var found = index is string name ? Items.FirstOrDefault(item => IsNamed(item, name)) : Items.ElementAtOrDefault(Convert.ToInt32(index, System.Globalization.CultureInfo.InvariantCulture) - 1);

        return found ?? throw new ArgumentException($"There is no {typeof(T).Name} \"{index}\".", nameof(index));
    }

    /// <summary>
    /// Goes through them.
    /// </summary>
    /// <returns>The enumerator.</returns>
    public IEnumerator GetEnumerator() => Items.ToList().GetEnumerator();

    /// <summary>
    /// Whether an object is the one with a name.
    /// </summary>
    /// <param name="item">The object.</param>
    /// <param name="name">The name.</param>
    protected abstract bool IsNamed(T item, string name);
}
