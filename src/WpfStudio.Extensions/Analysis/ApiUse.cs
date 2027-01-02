namespace WpfStudio.Extensions.Analysis;

/// <summary>
/// One thing that an assembly uses from another one.
/// </summary>
/// <param name="Assembly">The name of the assembly it is in.</param>
/// <param name="Type">The full name of its type. A nested type stands after a plus sign.</param>
/// <param name="Member">The member's name. Empty when the type itself is meant.</param>
/// <param name="Signature">The types of a method's parameters and result, which tell overloads apart.</param>
/// <param name="Kind">What is used.</param>
public sealed record ApiUse(string Assembly, string Type, string Member, string Signature, ApiUseKind Kind)
{
    private static readonly string[] AccessorPrefixes = ["get_", "set_", "add_", "remove_"];

    /// <summary>
    /// The type and member as people write them.
    /// </summary>
    public string DisplayName => Kind == ApiUseKind.Type ? Type : $"{Type}.{PlainMember}";

    // A property or event is used through methods such as get_Name, which nobody writes.
    private string PlainMember
    {
        get
        {
            if (Member == ".ctor")
            {
                return "new";
            }

            var prefix = AccessorPrefixes.FirstOrDefault(prefix => Member.StartsWith(prefix, StringComparison.Ordinal));

            return prefix is null ? Member : Member[prefix.Length..];
        }
    }
}
