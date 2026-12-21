# Practice with Order Desk

[User guide](../README.md) · [Open the player](../index.html#start)

Make a copy of this folder before practicing refactorings. **OrderDesk/CounterApp.csproj** is a WPF test project for editing, preview and test discovery. Use the separate executable CounterApp on the IDE’s Start page for F5, live inspection and UI recording.

## Inspect an order and run four tests

1. On Windows with the .NET 10 SDK, open [the test project](OrderDesk/CounterApp.csproj) with **Ctrl+Shift+O**. Restore its packages and build. The first restore needs the packages locally or access to the configured package sources.
2. Open [MainWindow.xaml](OrderDesk/MainWindow.xaml) and press **Shift+F7**. Expect Open orders, a zero and two buttons. With the caret on Add order, press **F4** and filter by Padding. Change one side, inspect the source, then undo.
3. In [OrderDesk.cs](OrderDesk/OrderDesk.cs), find Label and press **Ctrl+F6**. Swap the parameters. Check the call to Label in Current and in [OrderTests.cs](OrderDesk/OrderTests.cs). Cancel the review, or apply the change and save all files before testing.
4. In **View › Tests**, clear any filters, select All tests and run the project. Expect three methods and **four passing cases**. IncludesNumber has two inputs. Open [Guest.playlist](OrderDesk/Guest.playlist) to restrict the list to GuestLabel. Switch back to All tests before a full coverage run.
5. Try **Find unused code** for RetiredExport, **Code metrics** for Label and **Service registrations** for OrderDesk. [Reports.cs](OrderDesk/Reports.cs) adds the Report hierarchy, an external DateTime call and a WPF property for quick actions. [Guide.md](OrderDesk/Guide.md) and [Orders.csv](OrderDesk/Orders.csv) exercise document previews.

The practice files differ slightly from the clips. Use the declaration names if line numbers differ. RetiredExport deliberately has no callers.

## Test an API on your own computer

1. Open **Tools › API client**. Import [orders.json](orders.json) as a file. Select the Order desk collection. Its List orders request is a GET to `/orders`.
2. Open **Mock server** and choose **Mock from OpenAPI**. Inspect the example response. Clear **Free port** and set **48623** if available, then choose **Start**. Alternatively, keep **Free port** and update the collection’s `baseUrl` to the address the running mock displays.
3. Confirm the resolved address begins with the mock’s loopback address. Leave the mock running. On List orders, add a **Tests** check for status 200 and press **Ctrl+Enter**. Expect `{"id":104,"region":"North","paid":true}`. Open Tree and verify `$.id` is 104.
4. Save the request and open **Run** on the collection. Browse for [regions.csv](regions.csv) on the Data row. Both rows expect 200. To vary the query, add `region={{region}}` under Params and save first. The mock intentionally returns the same body for either region.
5. On a build with contract checking, choose **Check API against OpenAPI**, the imported description and latest history. Run the check. The recorded request should pass. If there is no history, send the saved request once with the mock active. Return to **Mock server** and choose **Stop**.

For import-only exercises use [orders.wsdl](orders.wsdl) or [session.har](session.har). They point to a reserved example hostname. The local REST mock does not implement SOAP, gRPC, SignalR or GraphQL.

## Find a recurring warning

Open **Debug › App logs** and browse to [orders.txt](orders.txt). Choose all time, enable all levels and search for `lookup`. Two warnings should remain. Select **Top messages** to see them grouped. Clear the search to find the invoice error.
