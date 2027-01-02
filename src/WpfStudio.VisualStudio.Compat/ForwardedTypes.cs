using System.Runtime.CompilerServices;

// .NET Framework has no such type, so the libraries of Visual Studio bring their own, and an extension that sets one of their
// "init" properties looks for it there.
[assembly: TypeForwardedTo(typeof(IsExternalInit))]
