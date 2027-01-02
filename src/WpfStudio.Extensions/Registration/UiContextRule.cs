namespace WpfStudio.Extensions.Registration;

/// <summary>
/// A condition an extension defines itself, such as "a C# project is open and the active file is XAML".
/// </summary>
/// <param name="Id">The condition's GUID.</param>
/// <param name="Name">Its name.</param>
/// <param name="Expression">The terms joined with <c>&amp;</c>, <c>|</c>, <c>!</c> and parentheses.</param>
/// <param name="Terms">What each term stands for.</param>
/// <param name="DelayMilliseconds">How long the condition must hold before it counts.</param>
public sealed record UiContextRule(
    Guid Id,
    string Name,
    string Expression,
    IReadOnlyDictionary<string, string> Terms,
    int DelayMilliseconds);
