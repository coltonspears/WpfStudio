using System.Windows;

namespace CounterApp;

public abstract class Report
{
    public abstract string Build();
}

public class Invoice : Report
{
    public override string Build() => DateTime.Today.ToString();
}

public class OrderTile : DependencyObject
{
    public string? Label { get; set; }
}
