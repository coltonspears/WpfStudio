using System.Reflection;

namespace WpfStudio.Extensions.Host.Brokered;

/// <summary>
/// A member of a service, as it is called through another copy of its interface.
/// </summary>
/// <param name="asked">The member that is called.</param>
/// <param name="own">The service's own.</param>
internal sealed class ServiceCall(MethodInfo asked, MethodInfo own)
{
    private readonly Type _asked = asked.ReturnType;

    /// <summary>
    /// Finds the member of a service.
    /// </summary>
    /// <param name="service">The class of the service.</param>
    /// <param name="asked">The member that is called.</param>
    public static ServiceCall Find(Type service, MethodInfo asked)
    {
        var values = ValuesOf(asked);
        var own = service
            .GetInterfaces()
            .Append(service)
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public))
            .Where(method => method.Name == asked.Name && !method.IsGenericMethodDefinition && ValuesOf(method).Count == values.Count)
            .MaxBy(method => ValuesOf(method).Zip(values).Count(pair => pair.First == pair.Second));

        return own is null
            ? throw new MissingMethodException($"The service {service.Name} has no {asked.Name} with {values.Count} values.")
            : new ServiceCall(asked, own);
    }

    /// <summary>
    /// Calls it.
    /// </summary>
    /// <param name="service">The service.</param>
    /// <param name="given">What the caller gives.</param>
    /// <returns>What the caller expects.</returns>
    public object? Run(object service, object?[] given)
    {
        var values = Arrange(given);
        if (!IsTask(_asked))
        {
            return ValueCopy.To(_asked, Start(service, values));
        }

        // As in Visual Studio, the service never runs on its caller's thread.
        var work = Task.Run(() => TaskResult.ReadAsync(Start(service, values)));

        return TaskResult.As(_asked, work);
    }

    private static List<Type> ValuesOf(MethodInfo method) => method
        .GetParameters()
        .Select(parameter => parameter.ParameterType)
        .Where(type => type != typeof(CancellationToken))
        .ToList();

    private static bool IsTask(Type type) => type.IsAssignableTo(typeof(Task)) || type == typeof(ValueTask) || TaskResult.IsValueTaskOf(type);

    private object? Start(object service, object?[] values) =>
        own.Invoke(service, BindingFlags.DoNotWrapExceptions, binder: null, values, culture: null);

    private object?[] Arrange(object?[] given)
    {
        var token = given.OfType<CancellationToken>().FirstOrDefault();
        var values = new Queue<object?>(given.Where(value => value is not CancellationToken));

        return
        [
            .. own
                .GetParameters()
                .Select(parameter => parameter.ParameterType == typeof(CancellationToken) ? token : ValueCopy.To(parameter.ParameterType, values.Dequeue()))
        ];
    }
}
