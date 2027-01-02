namespace WpfStudio.Extensions.Host.Loading.Fillers;

/// <summary>
/// What a member of a filler is.
/// </summary>
internal enum FillerMemberKind
{
    /// <summary>
    /// A method, a constructor among them.
    /// </summary>
    Method,

    /// <summary>
    /// A field of a structure.
    /// </summary>
    Field,

    /// <summary>
    /// A property that an attribute is given a value for.
    /// </summary>
    Setting
}
