namespace CounterApp;

public class OrderDesk
{
    private readonly string region = "North";
    private readonly int limit = 104;

    public string Label(string? name, int number)
    {
        if (name == null) return "Guest";
        return name + number;
    }

    public string Current() => Label(region, limit);

    // Intentionally unused for the Find unused code exercise.
    private void RetiredExport() { }
}
