using System.Linq.Expressions;
using System.Reflection;
using WpfStudio.Bridge.Agents;
using WpfStudio.Extensibility;

namespace WpfStudio.Extensions.Host.Studio;

/// <summary>
/// Finds the methods of a part that are tools for coding agents.
/// </summary>
internal static class AgentMethods
{
    /// <summary>
    /// The tools of a part.
    /// </summary>
    /// <param name="part">The part.</param>
    public static IReadOnlyList<AgentTool> Of(object part) =>
    [
        .. part
            .GetType()
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => ToolOf(part, method))
            .OfType<AgentTool>()
    ];

    private static AgentTool? ToolOf(object part, MethodInfo method)
    {
        if (method.GetCustomAttribute<AgentToolAttribute>() is not { } tool)
        {
            return null;
        }

        var types = method
            .GetParameters()
            .Select(parameter => parameter.ParameterType)
            .Append(method.ReturnType)
            .ToArray();

        return new AgentTool(tool.Name, tool.Description, method.CreateDelegate(Expression.GetDelegateType(types), part)) { Access = tool.Access };
    }
}
