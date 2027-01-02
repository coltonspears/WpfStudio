using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;

namespace WpfStudio.Extensions.Host.Loading;

/// <summary>
/// Finds out which extension something belongs to.
/// </summary>
internal static class Owners
{
    /// <summary>
    /// The extension whose code failed, or null when it was none.
    /// </summary>
    /// <param name="error">The failure.</param>
    public static string? Of(Exception error)
    {
        for (var cause = error; cause is not null; cause = cause.InnerException)
        {
            var owner = new StackTrace(cause).GetFrames()
                .Select(frame => Of(frame.GetMethod()?.Module.Assembly))
                .FirstOrDefault(id => id is not null);
            if (owner is not null)
            {
                return owner;
            }
        }

        return null;
    }

    /// <summary>
    /// The extension that a library belongs to, or null.
    /// </summary>
    /// <param name="library">The library.</param>
    public static string? Of(Assembly? library) => library is not null && AssemblyLoadContext.GetLoadContext(library) is ExtensionLoadContext context ? context.Id : null;
}
