namespace CounterApp;

/// <summary>The stock of one region, and what its orders have set aside.</summary>
public sealed partial class Warehouse(string region)
{
    private readonly Dictionary<string, int> stock = [];
    private readonly Dictionary<string, int> reserved = [];

    public string Region { get; } = region;

    /// <summary>Books a delivery in.</summary>
    public void Receive(string product, int quantity)
    {
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity));
        stock[product] = OnHand(product) + quantity;
    }

    /// <summary>Sets stock aside for an order, if there is enough of it.</summary>
    public bool Reserve(string product, int quantity)
    {
        if (Available(product) < quantity) return false;
        reserved[product] = Reserved(product) + quantity;
        return true;
    }

    /// <summary>Gives reserved stock back.</summary>
    public void Release(string product, int quantity)
    {
        reserved[product] = Math.Max(0, Reserved(product) - quantity);
    }

    /// <summary>Takes an order's stock off the shelf.</summary>
    public Parcel Ship(int order, string product, int quantity)
    {
        if (!Reserve(product, quantity))
        {
            throw new InvalidOperationException($"Not enough {product} in {Region}.");
        }

        stock[product] = OnHand(product) - quantity;
        Release(product, quantity);
        return new Parcel(order, product, quantity, Region);
    }

    /// <summary>What to order again, the emptiest shelf first.</summary>
    public IReadOnlyList<string> Reorder(int level)
    {
        return stock.Keys
            .Where(product => Available(product) < level)
            .OrderBy(Available)
            .ToList();
    }
}

public sealed record Parcel(int Order, string Product, int Quantity, string Region);
