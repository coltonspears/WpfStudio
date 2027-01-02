using System.Reflection;

namespace WpfStudio.Extensions.Host.Brokered;

/// <summary>
/// Passes the result of a task on as another kind of task.
/// </summary>
internal static class TaskResult
{
    private static readonly MethodInfo Typed = Method(nameof(TypeAsync));
    private static readonly MethodInfo TypedValue = Method(nameof(TypeValueAsync));

    /// <summary>
    /// Whether a type is a <see cref="ValueTask{TResult}"/>.
    /// </summary>
    /// <param name="type">The type.</param>
    public static bool IsValueTaskOf(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>);

    /// <summary>
    /// Waits for what a method has returned, if that is a task.
    /// </summary>
    /// <param name="returned">What it has returned.</param>
    /// <returns>The result. Null when it has none.</returns>
    public static async Task<object?> ReadAsync(object? returned)
    {
        if (returned is ValueTask plain)
        {
            await plain.ConfigureAwait(false);

            return null;
        }

        var task = returned is not null && IsValueTaskOf(returned.GetType())
            ? returned.GetType().GetMethod(nameof(ValueTask<>.AsTask))?.Invoke(returned, null) as Task
            : returned as Task;
        if (task is null)
        {
            return returned;
        }

        await task.ConfigureAwait(false);

        return task.GetType().GetProperty(nameof(Task<>.Result))?.GetValue(task);
    }

    /// <summary>
    /// Shows work as the kind of task that a caller expects.
    /// </summary>
    /// <param name="type">The kind of task.</param>
    /// <param name="work">The work.</param>
    public static object? As(Type type, Task<object?> work)
    {
        if (type == typeof(Task))
        {
            return work;
        }

        if (type == typeof(ValueTask))
        {
            return new ValueTask(work);
        }

        return (IsValueTaskOf(type) ? TypedValue : Typed)
            .MakeGenericMethod(type.GetGenericArguments())
            .Invoke(null, [work]);
    }

    private static MethodInfo Method(string name) =>
        typeof(TaskResult).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic) ?? throw new MissingMethodException(nameof(TaskResult), name);

    private static async Task<T?> TypeAsync<T>(Task<object?> work) => (T?)ValueCopy.To(typeof(T), await work.ConfigureAwait(false));

    private static async ValueTask<T?> TypeValueAsync<T>(Task<object?> work) => await TypeAsync<T>(work).ConfigureAwait(false);
}
