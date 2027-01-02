namespace WpfStudio.App.Features.Extensions;

/// <summary>
/// Says how long ago something was, in words.
/// </summary>
public static class Age
{
    private const double DaysPerMonth = 30.4;
    private const double DaysPerYear = 365.25;

    /// <summary>
    /// The time between two moments, such as "3 days ago".
    /// </summary>
    public static string Of(DateTimeOffset then, DateTimeOffset now)
    {
        var days = (now.LocalDateTime.Date - then.LocalDateTime.Date).Days;

        return days switch
        {
            <= 0  => "today",
            1     => "yesterday",
            < 31  => $"{days} days ago",
            < 365 => Count((int)(days / DaysPerMonth), "month"),
            _     => Count((int)Math.Max(1, days / DaysPerYear), "year")
        };
    }

    private static string Count(int number, string unit) => number == 1 ? $"1 {unit} ago" : $"{number} {unit}s ago";
}
