# Order desk

<img src="Assets/logo.png" alt="Order desk logo" width="300">

Review the **priority** queue first. The code behind it is in [OrderDesk.cs](OrderDesk.cs).

- Confirm the region
- Send an invoice
- Check the [due dates](#due-dates)

## Labels

An order's label is its region and number, or *Guest* for an order without a name.

```cs
var next = Label("North", 104);
```

> [!TIP]
> Print labels before noon, so the North van can take them.

## Regions

| Region | Van leaves | Orders today |
|--------|:----------:|-------------:|
| North  | 12:00      | 14           |
| South  | 13:30      | 9            |
| West   | 15:00      | 11           |

An order that misses its van goes with the next day's.

## Shipping

1. Reserve the stock.
2. Pack it, and print the label.
3. Ship it. The shelf count goes down when the van leaves.

A parcel over 20 kg needs two people. Write its weight on the label.

### Fragile goods

- Wrap each piece on its own.
- Mark all four sides of the box.
- Put the box on top of the stack, never under it.

## Returns

A customer has 14 days to send goods back.

1. Check the goods against the order.
2. Put them back on the shelf, or in the repair box.
3. Send the money back the same day.

> [!NOTE]
> Lamps are tested before they go back on the shelf.

## Due dates

Invoices are due in 30 days. Remind the customer after 25, and again on the day.

| Days | What to send |
|-----:|--------------|
| 25   | A reminder   |
| 30   | A second one |
| 45   | A call       |

The order file, [Orders.csv](Orders.csv), has the dates.
