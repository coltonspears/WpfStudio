namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A class that is created by its GUID.
/// </summary>
/// <param name="Id">The GUID.</param>
/// <param name="ClassName">The full name of the class.</param>
/// <param name="Assembly">The assembly file in the package, or the assembly's name when no file is given.</param>
public sealed record ClassRegistration(Guid Id, string ClassName, string Assembly);
