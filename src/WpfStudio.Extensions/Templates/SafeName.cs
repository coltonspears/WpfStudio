namespace WpfStudio.Extensions.Templates;

/// <summary>
/// Turns names into names that code may use.
/// </summary>
public static class SafeName
{
    /// <summary>
    /// The name with an underscore for each character that an identifier can't have.
    /// </summary>
    /// <param name="name">The name.</param>
    public static string Of(string name)
    {
        var safe = string.Concat(name.Select(letter => char.IsLetterOrDigit(letter) || letter == '_' ? letter : '_'));

        return safe.Length == 0 || char.IsDigit(safe[0]) ? "_" + safe : safe;
    }

    /// <summary>
    /// The name in the form that namespaces have, in which the dots stay.
    /// </summary>
    /// <param name="name">The name.</param>
    public static string OfNamespace(string name) => string.Join('.', name.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(Of));
}
