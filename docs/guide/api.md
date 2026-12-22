# API client

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#openapi)

[Watch the full demo](walkthroughs/api.mp4) · 15 minutes · All 17 topics in one narrated video

**In this chapter**

- [Build a collection from OpenAPI](#build-a-collection-from-openapi)
- [Run a local mock server](#run-a-local-mock-server)
- [Send requests](#send-requests)
- [Sign in with tokens and API keys](#sign-in-with-tokens-and-api-keys)
- [Test a response and capture a value](#test-a-response-and-capture-a-value)
- [Compare saved responses](#compare-saved-responses)
- [Run a request collection](#run-a-request-collection)
- [Repeat a run for rows of data](#repeat-a-run-for-rows-of-data)
- [Check responses against a contract](#check-responses-against-a-contract)
- [Plan a bounded load run](#plan-a-bounded-load-run)
- [Turn a WSDL into a SOAP request](#turn-a-wsdl-into-a-soap-request)
- [Import browser traffic or Insomnia requests](#import-browser-traffic-or-insomnia-requests)
- [Pair a GraphQL query with variables](#pair-a-graphql-query-with-variables)
- [Prepare a gRPC call](#prepare-a-grpc-call)
- [Connect to a WebSocket or event stream](#connect-to-a-websocket-or-event-stream)
- [Prepare a SignalR invocation](#prepare-a-signalr-invocation)
- [Generate C# from JSON](#generate-c-from-json)

## Build a collection from OpenAPI

[Watch the clip](clips/openapi.mp4) · 48 seconds · Walkthrough · Available in 0.1.19

Start from the included orders.json contract: Order desk, a small order service with 11 operations, an example for each and two ways to sign in. Importing it contacts no server.

1. In the API client, choose Import a file and pick orders.json.
2. Expand Order desk. Each tag is a folder: Orders, Customers, Products, Reports and Sign-in.
3. Open Get an order. `{{baseUrl}}` comes from the contract's server, and the id path parameter holds its example, 104.
4. Open Create an order and select Body. The JSON is the contract's example, ready to send.

Import [orders.json](examples/orders.json) to follow along. An operation without a tag, such as Check the service, sits at the top of the collection. Query parameters arrive switched off unless the contract requires them, with values from its examples. The contract's security schemes become the collection's sign-in and its secret variables.

The same import area accepts Postman collections, HAR files and Insomnia exports, and pasted curl commands are parsed as requests. For an existing C# endpoint or client, browse **In code**. Inspect inferred parameters and replace unknown values before sending a generated request.

## Run a local mock server

[Watch the clip](clips/mock.mp4) · 46 seconds · Walkthrough · Available in 0.1.19

The mock answers every operation in the imported contract from its examples, on this computer only, so you can try an API before its back end exists. The practice contract's address uses port 48623. Use any port that is free on your computer.

1. Choose Mock server, pick Order desk as the collection to mock, then Mock from OpenAPI.
2. Select a route. Its first success answers, and its other responses wait for a request that asks for them.
3. Clear Free port, set the port to 48623 and choose Start.
4. Close the panel. The server keeps running, and the toolbar button shows its port.

A request picks another response with the `x-mock-response` header, by status such as 404 or by the response's name. If you keep Free port, put the address the panel shows in the collection's baseUrl, or choose a variable and Use in environment. Requests received lists every call with its headers and body. The mock does not check credentials.

Connection refused usually means the port differs or the mock is stopped. A missing route calls for checking the method and path. Choose Stop when you finish, even if the panel was closed; the mock also stops when the solution closes or WpfStudio exits.

## Send requests

[Watch the clip](clips/http.mp4) · 53 seconds · Walkthrough · Available in 0.1.19

Start the mock first, so every Order desk operation has a server to answer it. The mock does not check credentials, so these requests work before you set up sign-in. Check the resolved address under each request's address before sending.

1. Open Check the service and choose Send. It is the one operation that needs no sign-in.
2. Open List orders and tick region under Query parameters. The address follows the table.
3. Send it. The response lists the North region's three orders.
4. Open Get an order and send it. Its path parameter is already 104.
5. Open Create an order and send its example body. The mock answers 201 Created.
6. Open History in the sidebar. It keeps every request you send.

To start from nothing, choose New request and type an address such as `{{baseUrl}}/orders?region=North&limit=10`. The address and the Params table update one another. Untick a parameter to keep it without sending it. Path values such as `{id}` have a table of their own. Ctrl+Enter sends from anywhere in the request.

If Send fails, check missing variables, host, port, proxy and certificate details in that order. A running local mock shows its address. Check the address again each time you use Free port.

## Sign in with tokens and API keys

[Watch the clip](clips/oauth.mp4) · 92 seconds · Walkthrough · Available in 0.1.19

Order desk wants a bearer token on most operations and an API key on its reports, and the import read both from the contract. The practice credentials below work only against the local mock, which accepts any. Keep real tokens and client secrets out of examples.

1. Right-click Order desk and choose Collection settings. bearerToken and apiKey are secret variables.
2. Type the practice key `od-reports-7731` into apiKey. A secret is masked on screen.
3. Select Auth. Choose OAuth 2.0 and the Client credentials grant.
4. Set Token URL to `{{baseUrl}}/oauth/token`. Enter the client ID `desk-app`, any secret and the scopes `orders:read orders:write`.
5. Choose Get new token and check when it expires. Then choose Save.
6. Open List orders. Its Auth inherits the collection's sign-in. Send it.
7. Open the mock and select the call. Its Authorization header carries the bearer token.
8. Open Daily sales. Its Auth sends `{{apiKey}}` in the X-API-Key header. Send it.
9. Select that call in the mock. The key arrived in its header, and the report came back.

Secrets are protected for your Windows account when saved, and left out when a collection is exported. WpfStudio renews an expired token before it sends. A request's own Auth replaces the collection's, as on Daily sales and Check the service. Keep credential copying disabled when sharing a request.

For a sign-in with a user, choose Authorization code (with PKCE) and register the redirect address your provider expects. **Get new token** opens the browser and waits up to five minutes for one local callback. If the browser succeeds but WpfStudio times out, verify the registered callback and port. Check scopes separately from token expiry.

## Test a response and capture a value

[Watch the clip](clips/checks.mp4) · 73 seconds · Walkthrough · Available in 0.1.19

With the mock running, List orders returns three orders. A test checks each response as it arrives, and a capture keeps a value from it for the requests that follow: here the first order's id, for Get an order.

1. Open List orders and its Tests section. Choose Add test: it expects status 200.
2. Send it, open Tree in the response, and expand the first order.
3. Right-click region and choose Add test for this value: it expects North.
4. Send again: both tests pass, and the count shows beside the status.
5. Choose Add capture. Name it orderId, and take it from `$[0].id`, the first order's id.
6. Send and save. The capture stores 104 in orderId, a variable of the collection.
7. Open Get an order, type `{{orderId}}` as its id, and save it.
8. Send it. The response details show the address it used: /orders/104.

In Tree, right-click any value to copy its path, test it or capture it. List orders returns an array, so its paths start at `$[0]`; a single order, such as Get an order's, starts at `$`. The response's Tests tab lists each check with what it found.

Captures write to the active environment, or to the collection when none is chosen. Mark sensitive captures secret. If a later request uses an old value, check the environment and rerun the request that produces it.

## Compare saved responses

[Watch the clip](clips/history.mp4) · 56 seconds · Walkthrough · Available in 0.1.19

A saved request keeps the responses it gets. The mock answers with another of its responses when a request asks, which gives two different responses to compare without changing anything else.

1. Open Get an order and send it: the mock answers 200, with order 104.
2. Under Headers, add `x-mock-response` with the value 404, and send again.
3. Open History in the response: each response is kept, newest first.
4. Choose the 404, then pick the 200 under Compare with.
5. The comparison lists what changed: here the status and the body, line by line.
6. Point at a kept response to see the request it answered: method and address.

History keeps up to 20 responses per request, with status, timing, headers, sent request details and up to 128 KB of the body. Remove the `x-mock-response` header afterwards, or the mock keeps answering 404.

If comparison is unavailable, confirm that two responses exist on that request. For a large body, save the response separately before relying on a complete comparison.

## Run a request collection

[Watch the clip](clips/runner.mp4) · 50 seconds · Walkthrough · Available in 0.1.19

The runner sends every request of a folder or collection in order, with their tests and captures. Order requests so that producers come before consumers: in Orders, List orders captures orderId before Get an order uses it.

1. Right-click the Orders folder and choose Run.
2. Set Iterations to 2 and the delay to 200 ms, and tick Stop at the first failure.
3. Choose Run. Each result appears as its response arrives.
4. List orders passes its 2 tests, and Get an order gets 200 with the orderId it captured.
5. The summary counts what passed. Save it as JSON, or JUnit XML for a build server.

A missing capture on the first request can cause several later failures. Read the first failing check before investigating later missing-variable errors, and rerun a small folder first.

A collection can contain writes: Orders creates, changes and deletes orders, which the mock accepts and forgets. Inspect methods and destinations before running against a real server. Captured values survive a run, so restore any environment values that you changed for the exercise.

## Repeat a run for rows of data

[Watch the clip](clips/data.mp4) · 52 seconds · Walkthrough · Requires a newer build than 0.1.19

Use [regions.csv](examples/regions.csv): two rows, North and West, each with the status to expect. Each row is one pass of the run, and its columns are variables for that pass. A column that no request uses is listed as unused in the preview.

1. In List orders, set region to `{{region}}` and save, so each row can fill it in.
2. Right-click Orders, choose Run, and Browse on the Data row for regions.csv.
3. The preview shows both rows. region is used, and expectedStatus checks each status.
4. Choose Run. Each row is one pass of the folder, under a header of its own.
5. Both rows pass: List orders asked for North, then West, and got the expected 200.

Row values override the environment and collection. A capture made earlier in that pass can override a row. The expectedStatus column checks each response.

Review the first 20 rows before running. Limit the range or rerun the previously failed rows. Files are limited to 10 MB and runs to 1,000 rows. A malformed file reports the line to inspect.

## Check responses against a contract

[Watch the clip](clips/contract.mp4) · 58 seconds · Walkthrough · Requires a newer build than 0.1.19

The check holds each request's latest response against what the OpenAPI document says it should be, so it can run on recorded history and send nothing. A request with no response yet has no evidence to check.

1. Choose Tools › Check API against OpenAPI.
2. Pick Order desk, orders.json, and Latest responses from history, which sends nothing.
3. Choose Check. A request never sent has no response in its history to check.
4. Not called is empty: every operation in the contract has a request.
5. Close the check, open Get a customer, and send it.
6. Check again: Get a customer passes, because its response fits the contract.

Matching goes by HTTP method and path, then status, content type, required headers and JSON shape. Each finding can include a JSON pointer.

An operation under Not called is a coverage gap. A missing history item is different from a schema violation. For a fresh check, review the write-request option before sending anything. Export Markdown or JSON.

## Plan a bounded load run

[Watch the clip](clips/load.mp4) · 30 seconds · Setup tour · Requires a newer build than 0.1.19

Use a test server you own or have permission to exercise. Validate a single request and its checks before increasing concurrency. The clip stops before Start.

1. Choose API load run. Check the destination first.
2. Choose a saved request, environment and user count.
3. Set duration and failure thresholds. Review the limits before Start.

Choose one low-cost GET, a short duration, a gradual ramp and a pause between requests. Define a limit for the 95th percentile and an acceptable error rate. The program does not fetch OAuth tokens during the run.

Use Stop if the test affects other users. Compare percentiles and errors together. A quick error can lower apparent latency. Captures are scoped to each virtual user and response bodies are discarded.

## Turn a WSDL into a SOAP request

[Watch the clip](clips/soap.mp4) · 29 seconds · Walkthrough · Requires a newer build than 0.1.19

Import the included orders.wsdl. It uses an example address. Replace it with an authorized development endpoint before sending. Confirm the SOAP version and action on each port.

1. Import a local WSDL 1.1 document.
2. Expand Orders and its SOAP port. Select GetOrder.
3. Inspect the generated XML envelope and replace the sample id.

The [WSDL example](examples/orders.wsdl) creates a POST for GetOrder. Check SOAPAction for SOAP 1.1 or the action on the SOAP 1.2 content type. The sample id is zero. Replace it and confirm the generated fault test.

The example host is intentionally unreachable. For imports split across servers, try the service’s ?singleWsdl endpoint. External schemas outside the supported import scope are skipped. WSDL 2.0 is unsupported.

## Import browser traffic or Insomnia requests

[Watch the clip](clips/har.mp4) · 30 seconds · Walkthrough · Requires a newer build than 0.1.19

Use the synthetic session.har file first. Review sensitive query and body values before saving real captures. Never replay a collection blindly because it can contain writes.

1. Choose Import a file for a HAR or Insomnia v4 export.
2. Expand the imported session and check the method and path.
3. Inspect retained requests before selecting one to replay.

The [practice capture](examples/session.har) has one GET for order 104 on an example host. WpfStudio skips browser-only headers, static assets and duplicates. It does not keep recorded responses.

For Insomnia, use format 4 JSON. Check the first workspace with requests and its base environment. Replace template tags and re-create any required sub-environment values. YAML v5 is unsupported.

## Pair a GraphQL query with variables

[Watch the clip](clips/graphql.mp4) · 32 seconds · Walkthrough · Available in 0.1.19

Try a query with a required ID. A red warning under the query can point to invalid variables JSON. Fix it before investigating a schema mismatch.

1. Set the GraphQL endpoint and choose GraphQL under Body.
2. Declare $id in the query. The empty variables box needs a value.
3. Supply a JSON object with id set to 104 and check the warning clears.

Try `query Order($id: ID!) { order(id: $id) { region paid } }` and variables `{"id":104}`. Your server needs matching fields. Use a schema from the endpoint, an SDL file or saved introspection JSON for completion.

Use Ctrl+Space to inspect fields and arguments. Check the GraphQL errors array even when HTTP returns 200. The included REST mock does not implement GraphQL.

## Prepare a gRPC call

[Watch the clip](clips/grpc.mp4) · 31 seconds · Setup tour · Requires a newer build than 0.1.19

Start with a unary method on a local test service. Add the .proto and any import directories, or use reflection on a server that supports it. The port must serve gRPC.

1. Choose gRPC in Body and enter the service address.
2. Under Descriptors, add a .proto file or use Server reflection.
3. Pick the service and method. Check the message and deadline.

The editor uses protobuf JSON. Select the method before editing the sample message, then set a deadline and metadata. Inspect status and trailers for unary calls or Messages for a server stream.

Use Reset message if the example still reflects an earlier edit. Check imports when descriptors fail. Client-streaming and bidirectional methods are listed with Send disabled.

## Connect to a WebSocket or event stream

[Watch the clip](clips/streams.mp4) · 32 seconds · Setup tour · Available in 0.1.19

Use an authorized development socket. The button changes to Connect for a WebSocket address. For an event stream, send the HTTP request that returns text/event-stream.

1. Start with an ordinary request and check its headers.
2. Enter a ws:// or wss:// address. Send becomes Connect.
3. Use the Stream log to follow incoming events and messages.

For WebSockets, check headers, authentication and subprotocol before Connect. Send text or JSON and inspect timestamps and sizes. For HTTP event streams check for a text/event-stream response.

The log retains the newest 2,000 entries. Use Stop for an event stream. Closing the request tab disconnects it, so copy any evidence you need first.

## Prepare a SignalR invocation

[Watch the clip](clips/signalr.mp4) · 30 seconds · Setup tour · Requires a newer build than 0.1.19

Use the JSON protocol on a development hub. For a method taking one string, the arguments are an array such as `["orders"]`. Choose whether you need a result before invoking.

1. Open Stream and switch the connection kind to SignalR hub.
2. Use the hub’s HTTPS address and check the negotiation settings.
3. Enter Join and a JSON argument array. Connect before invoking.

Read the negotiate, connect and handshake messages in order. Check the invocation number when several methods are active. Choose whether to wait, send without waiting or stream results.

Only JSON over WebSockets is supported here. A disconnected session needs Reconnect. If the server rejects the invocation, verify the method name and argument order before repeating a write.

## Generate C# from JSON

[Watch the clip](clips/models.mp4) · 58 seconds · Walkthrough · Available in 0.1.19

Use a mock response as input, and choose the target project's serializer and C# version. One sample cannot show every nullable or optional field, so check the result against a second response, or start from the contract's schemas.

1. Open Get an order and send it: one order, with its lines in an array.
2. Choose Generate C# beside the response. The JSON sample is the response itself.
3. Name the top-level type Order. Each item of lines becomes a class of its own.
4. Choose the serializer and the C# version your project uses.
5. Tick Records instead of classes: Order and Line become records.
6. Choose OpenAPI schemas and tick Order to use the contract's own types instead.

Select a namespace before saving, and check for existing filenames. Check collection types, optional members and generated JSON property names.

OpenAPI schemas brings along the schemas a type uses, such as OrderLine, with the optional fields the contract describes. Build the project and deserialize a second sample to verify the mapping.
