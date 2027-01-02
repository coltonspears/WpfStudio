namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A package class, which is the part of an extension that is loaded and initialized.
/// </summary>
/// <param name="Id">The package's GUID.</param>
/// <param name="Name">Its name.</param>
/// <param name="ClassName">The full name of its class.</param>
/// <param name="Assembly">The assembly file in the package, or the assembly's name when no file is given.</param>
/// <param name="CanLoadInBackground">Whether it may be initialized off the UI thread.</param>
public sealed record PackageRegistration(Guid Id, string Name, string ClassName, string Assembly, bool CanLoadInBackground);
