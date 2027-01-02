using System.Reflection.Metadata;

namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// A member that an extension uses of a type WpfStudio doesn't have.
/// </summary>
/// <param name="Name">The member's name.</param>
/// <param name="Kind">What it is.</param>
/// <param name="Signature">Its signature in the assembly that gets it. A setting has that of its setter.</param>
/// <param name="IsStatic">Whether it belongs to the type and not to an object.</param>
/// <param name="Arity">How many type parameters a method has.</param>
internal sealed record FillerMember(string Name, FillerMemberKind Kind, BlobHandle Signature, bool IsStatic = false, int Arity = 0);
