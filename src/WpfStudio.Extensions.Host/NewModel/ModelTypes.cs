using System.IO;
using System.Reflection;
using Microsoft.Internal.VisualStudio.Extensibility.Framework;
using Microsoft.ServiceHub.Framework;
using Microsoft.VisualStudio.Extensibility;
using WpfStudio.Extensions.Host.Loading;

namespace WpfStudio.Extensions.Host.NewModel;

/// <summary>
/// What an extension of the newer model adds, as its libraries say it.
/// </summary>
internal sealed record ModelTypes
{
    private const BindingFlags AnyOwn = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>
    /// The class of the extension itself. Null when it has none.
    /// </summary>
    public Type? Extension { get; private init; }

    /// <summary>
    /// The classes of its commands, windows and others.
    /// </summary>
    public IReadOnlyList<Type> Classes { get; private init; } = [];

    /// <summary>
    /// The properties that describe its menus and kinds of files.
    /// </summary>
    public IReadOnlyList<PropertyInfo> Properties { get; private init; } = [];

    /// <summary>
    /// The services that it offers to other extensions.
    /// </summary>
    public IReadOnlyList<ServiceMoniker> Services { get; private init; } = [];

    /// <summary>
    /// Why some of its classes can't be used.
    /// </summary>
    public IReadOnlyList<Exception> Problems { get; private init; } = [];

    /// <summary>
    /// Loads the libraries of a package and reads them.
    /// </summary>
    /// <param name="context">Loads the libraries.</param>
    /// <param name="libraries">The files of those with something to add.</param>
    /// <returns>One for each extension in them. A library without an extension belongs to the first.</returns>
    public static IReadOnlyList<ModelTypes> Read(ExtensionLoadContext context, IEnumerable<string> libraries)
    {
        var all = libraries.Select(library => Read(context.LoadOwn(library))).ToList();
        var first = all.Find(types => types.Extension is not null) ?? new ModelTypes();
        var joined = all
            .Where(types => types.Extension is null)
            .Aggregate(first, (sum, more) => sum.With(more));

        return [joined, .. all.Where(types => types.Extension is not null && types != first)];
    }

    private static ModelTypes Read(Assembly library)
    {
        var problems = new List<Exception>();
        var types = TypesOf(library, problems).ToList();
        var classes = types.Where(type => !type.IsAbstract && type.IsDefined(typeof(VisualStudioContributionAttribute), inherit: false)).ToList();

        return new ModelTypes
        {
            Extension = classes.FirstOrDefault(type => type.IsAssignableTo(typeof(ExtensionCore))),
            Classes = [.. classes.Where(type => !type.IsAssignableTo(typeof(ExtensionCore)))],
            Properties =
            [
                .. types
                    .SelectMany(type => type.GetProperties(AnyOwn))
                    .Where(property => property.IsDefined(typeof(VisualStudioContributionAttribute), inherit: false))
            ],
            Services = ServicesOf(library, problems),
            Problems = problems
        };
    }

    private static List<ServiceMoniker> ServicesOf(Assembly library, List<Exception> problems)
    {
        try
        {
            return
            [
                .. library
                    .GetCustomAttributes<ServiceFactoryRegistrationAttribute>()
                    .Where(registration => registration.FactoryType == typeof(ExtensionProvidedDescriptorFactory))
                    .Select(registration => registration.Moniker)
            ];
        }
        catch (Exception error) when (error is TypeLoadException or FileNotFoundException or CustomAttributeFormatException)
        {
            problems.Add(error);

            return [];
        }
    }

    // A class that builds on something WpfStudio doesn't have is left out, and the others still work.
    private static IEnumerable<Type> TypesOf(Assembly library, List<Exception> problems)
    {
        try
        {
            return library.GetTypes();
        }
        catch (ReflectionTypeLoadException error)
        {
            problems.AddRange(error.LoaderExceptions.OfType<Exception>().DistinctBy(problem => problem.Message));

            return error.Types.OfType<Type>();
        }
    }

    private ModelTypes With(ModelTypes more) => this with
    {
        Classes = [.. Classes, .. more.Classes],
        Properties = [.. Properties, .. more.Properties],
        Services = [.. Services, .. more.Services],
        Problems = [.. Problems, .. more.Problems]
    };
}
