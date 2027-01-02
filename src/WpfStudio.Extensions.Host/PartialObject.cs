using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;

namespace WpfStudio.Extensions.Host;

/// <summary>
/// Makes an object look like one of Visual Studio's large interfaces. What the object has is called by name; what it lacks is answered with "not implemented".
/// So a class shows at a glance what of an interface works, instead of hiding it among hundreds of empty members.
/// </summary>
internal class PartialObject : DispatchProxy, IPartialObject
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly ConcurrentDictionary<Lookup, MethodInfo?> Found = new();

    private object _target = new();

    object IPartialObject.Target => _target;

    /// <summary>
    /// Shows an object as an interface.
    /// </summary>
    /// <typeparam name="T">The interface.</typeparam>
    /// <param name="target">The object that does the work.</param>
    /// <returns>An object with the interface.</returns>
    public static T Of<T>(object target)
        where T : class
    {
        var shown = Create<T, PartialObject>();
        if (shown is PartialObject partial)
        {
            partial._target = target;
        }

        return shown;
    }

    /// <summary>
    /// The member of a class that answers for a member of an interface.
    /// </summary>
    /// <param name="type">The class.</param>
    /// <param name="asked">The interface's member.</param>
    /// <returns>The class's member, or null.</returns>
    internal static MethodInfo? Find(Type type, MethodInfo asked)
    {
        var parameters = asked.GetParameters();

        return Array.Find(type.GetMethods(Members), own => own.Name == asked.Name && Matches(own.GetParameters(), parameters));
    }

    /// <inheritdoc/>
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);

        // COM brings every call to the thread that the object lives on, and extensions rely on that.
        return ThreadHelper.CheckAccess() ? Call(targetMethod, args) : ThreadHelper.JoinableTaskFactory.Run(async () =>
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();

            return Call(targetMethod, args);
        });
    }

    private static bool Matches(ParameterInfo[] own, ParameterInfo[] asked) =>
        own.Length == asked.Length && own.Zip(asked).All(pair => pair.First.ParameterType == pair.Second.ParameterType);

    private object? Call(MethodInfo asked, object?[]? args) => Found.GetOrAdd(new Lookup(_target.GetType(), asked), lookup => Find(lookup.Type, lookup.Asked)) is { } own
        ? own.Invoke(_target, BindingFlags.DoNotWrapExceptions, binder: null, args, culture: null)
        : Refuse(asked, args);

    private object? Refuse(MethodInfo asked, object?[]? args)
    {
        var isEvent = asked.IsSpecialName && (asked.Name.StartsWith("add_", StringComparison.Ordinal) || asked.Name.StartsWith("remove_", StringComparison.Ordinal));
        if (isEvent)
        {
            // An event that never happens does no harm.
            return null;
        }

        if (asked.ReturnType != typeof(int) || asked.DeclaringType?.Namespace?.EndsWith(".Interop", StringComparison.Ordinal) != true)
        {
            throw new NotImplementedException($"{asked.DeclaringType?.Name}.{asked.Name} isn't available in WpfStudio.");
        }

        var parameters = asked.GetParameters();
        for (var index = 0; index < parameters.Length; index++)
        {
            if (parameters[index].IsOut && args is not null && parameters[index].ParameterType.GetElementType() is { } type)
            {
                args[index] = type.IsValueType ? Activator.CreateInstance(type) : null;
            }
        }

        return VSConstants.E_NOTIMPL;
    }

    private sealed record Lookup(Type Type, MethodInfo Asked);
}
