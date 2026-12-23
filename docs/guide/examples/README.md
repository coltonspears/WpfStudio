# Practice with Order Desk

[User guide](../README.md) · [Open the player](../index.html#start)

Make a copy of this folder before practicing refactorings. **OrderDesk/CounterApp.csproj** is a WPF test project for editing, preview and test discovery. Use the separate executable CounterApp on the IDE’s Start page for F5, live inspection and UI recording.

## Inspect an order and run four tests

1. On Windows with the .NET 10 SDK, open [the test project](OrderDesk/CounterApp.csproj) with **Ctrl+Shift+O**. Restore its packages and build. The first restore needs the packages locally or access to the configured package sources.
2. Open [MainWindow.xaml](OrderDesk/MainWindow.xaml) and press **Shift+F7**. Expect Open orders, a zero and two buttons. With the caret on Add order, press **F4** and filter by Padding. Change one side, inspect the source, then undo.
3. In [OrderDesk.cs](OrderDesk/OrderDesk.cs), find Label and press **Ctrl+F6**. Swap the parameters. Check the call to Label in Current and in [OrderTests.cs](OrderDesk/OrderTests.cs). Cancel the review, or apply the change and save all files before testing.
4. In **View › Tests**, clear any filters, select All tests and run the project. Expect three methods and **four passing cases**. IncludesNumber has two inputs. Open [Guest.playlist](OrderDesk/Guest.playlist) to restrict the list to GuestLabel. Switch back to All tests before a full coverage run.
5. Try **Find unused code** for RetiredExport, **Code metrics** for Label and **Service registrations** for OrderDesk. [Reports.cs](OrderDesk/Reports.cs) adds the Report hierarchy, an external DateTime call and a WPF property for quick actions. [Warehouse.cs](OrderDesk/Warehouse.cs) is there to move around in: nothing calls it, so it can turn up as unused as well.

The practice files differ slightly from the clips. Use the declaration names if line numbers differ. RetiredExport deliberately has no callers.

## Find your way around it

These go with the Workspace and navigation chapter.

1. Press **Ctrl+P** and type `wst` for [Warehouse.Stock.cs](OrderDesk/Warehouse.Stock.cs), then `orderdesk.cs:10` for a line of [OrderDesk.cs](OrderDesk/OrderDesk.cs). In [Warehouse.cs](OrderDesk/Warehouse.cs), press **Alt+M**: the members of its other file are listed too, dimmed.
2. In Solution Explorer, right-click the tree and try each choice of **File nesting**. [MainWindow.xaml](OrderDesk/MainWindow.xaml), [appsettings.json](OrderDesk/appsettings.json) and Warehouse.cs each have a file to go under them.
3. Open [Guide.md](OrderDesk/Guide.md) and choose **Split**. Change a line, and follow the link to the due dates.
4. Open [Orders.csv](OrderDesk/Orders.csv) and choose **Preview**. One total is wrong: order 225 should be 12.00. Double-click its row in **Split**, and fix it in the text. [Stock.tsv](OrderDesk/Stock.tsv) is separated by tabs.
5. Open [logo.png](OrderDesk/Assets/logo.png), choose **Quick look**, then **Copy XAML**. Paste it into MainWindow.xaml, build, and press **Shift+F7**. [orders.ico](OrderDesk/Assets/orders.ico) holds five sizes.

## Test an API on your own computer

[orders.json](orders.json) describes Order desk, a practice API with 11 operations: orders, customers, products, a daily sales report and a token endpoint. The local mock answers all of them from the contract's examples, and accepts any credentials.

1. Open **Tools › API client** and import [orders.json](orders.json) as a file. Expand Order desk: each tag is a folder, and Check the service sits at the top.
2. Choose **Mock server**, pick Order desk and choose **Mock from OpenAPI**. Clear **Free port**, set **48623** and choose **Start**. If that port is taken, keep **Free port** and put the address the panel shows in the collection's `baseUrl`.
3. Send Check the service, List orders and Get an order. Expect three orders from List orders, and order 104 with two lines from Get an order. Create an order answers 201 Created.
4. Right-click Order desk and choose **Collection settings**. Type `od-reports-7731` into apiKey. Under **Auth**, choose OAuth 2.0 with Client credentials, set Token URL to `{{baseUrl}}/oauth/token` and client ID `desk-app`, then choose **Get new token** and **Save**. Send List orders and Daily sales, and look for their Authorization and X-API-Key headers under **Requests received** in the mock.
5. On List orders, add a **Tests** check for status 200 and a capture of `$[0].id` as orderId. Send and save, then type `{{orderId}}` as Get an order's id. Add `x-mock-response: 404` to a request's headers to get its 404 response instead.
6. Right-click the Orders folder and choose **Run**. Set List orders' region to `{{region}}` first, and browse for [regions.csv](regions.csv) on the Data row: both rows expect 200. The mock returns the same three orders for either region.
7. On a build with contract checking, choose **Tools › Check API against OpenAPI** with Order desk, orders.json and latest history. A request you sent should pass. Return to **Mock server** and choose **Stop**.

For import-only exercises use [orders.wsdl](orders.wsdl) or [session.har](session.har). They point to a reserved example hostname. The local REST mock does not implement SOAP, gRPC, SignalR or GraphQL.

## Find a recurring warning

Open **Debug › App logs** and browse to [orders.txt](orders.txt). Choose all time, enable all levels and search for `lookup`. Two warnings should remain. Select **Top messages** to see them grouped. Clear the search to find the invoice error.
