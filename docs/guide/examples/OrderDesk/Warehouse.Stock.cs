namespace CounterApp;

public sealed partial class Warehouse
{
    /// <summary>What is on the shelf, reserved or not.</summary>
    public int OnHand(string product) => stock.GetValueOrDefault(product);

    /// <summary>What orders have set aside.</summary>
    public int Reserved(string product) => reserved.GetValueOrDefault(product);

    /// <summary>What a new order can still have.</summary>
    public int Available(string product) => OnHand(product) - Reserved(product);
}
