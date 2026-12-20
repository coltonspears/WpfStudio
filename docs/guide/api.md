# API client

[All chapters](README.md) · [Practice files](examples/README.md) · [Offline viewer](index.html#http)

[Watch the full demo](walkthroughs/api.mp4) · 10 minutes · All 17 topics in one narrated video

**In this chapter**

- [Build an HTTP request](#build-an-http-request)
- [Build a collection from OpenAPI](#build-a-collection-from-openapi)
- [Run a local mock server](#run-a-local-mock-server)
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
- [Set up OAuth for a request](#set-up-oauth-for-a-request)
- [Generate C# from JSON](#generate-c-from-json)

## Build an HTTP request

[Watch the clip](clips/http.mp4) · 30 seconds · Walkthrough · Available in 0.1.19

Use the local mock server walkthrough first if you have no endpoint. Match its port in the address. Start with a GET and check the resolved host before sending.

1. Open Tools › API client and start a new request.
2. Enter a GET address with ?region=North. Check Params.
3. Add limit=10. Confirm both values in the URL before Ctrl+Enter.

Use the collection’s `{{baseUrl}}` or type the local mock address. The URL and Params editor update one another. Disable a parameter to keep it for later without sending it. Enter path values separately for segments such as `{id}`.

If Send fails, check missing variables, host, port, proxy and certificate details in that order. A running local mock prints its address. Check the address again each time you use Free port.

## Build a collection from OpenAPI

[Watch the clip](clips/openapi.mp4) · 31 seconds · Walkthrough · Available in 0.1.19

Try the included orders.json contract. It defines GET /orders, an Order schema and one example. You can explore the imported operation without contacting a server.

1. Choose Import a file in the API client.
2. Expand Order desk to find the List orders request.
3. Open it. Check the method, path and resolved baseUrl.

Import [orders.json](examples/orders.json), then inspect List orders. Verify GET, the /orders path and a resolved loopback URL. The same import area accepts other supported request formats. Pasted curl commands are parsed as requests.

For an existing C# endpoint or client, browse **In code**. Inspect inferred parameters and replace unknown values before sending a generated request.

## Run a local mock server

[Watch the clip](clips/mock.mp4) · 30 seconds · Walkthrough · Available in 0.1.19

Use the imported Order desk collection. Choose a free port or clear Free port and set the port in the example file. Only use a port available on your computer. Stop the mock when finished.

1. Open Mock server. Choose the collection and Mock from OpenAPI.
2. Verify GET /orders and its 200 response before starting.
3. Select Start. Use the displayed address as your request base URL.

The practice contract uses `http://127.0.0.1:48623`. If you leave Free port enabled, copy the displayed address to the collection’s baseUrl. Keep the /orders path. A successful GET returns id 104, region North and paid true.

Connection refused usually means the port differs or the mock is stopped. A missing route calls for checking the method and path. Choose Stop when you finish, even if the server panel was closed.

## Test a response and capture a value

[Watch the clip](clips/checks.mp4) · 29 seconds · Walkthrough · Available in 0.1.19

With the mock running, expect a 200 status. Then capture `$.id` as orderId and reference `{{orderId}}` in a later request. Choose the environment that should receive it.

1. Open Tests. Add a status check that expects 200.
2. Send the request. Check the pass count beside the response.
3. Add a capture. Enter a variable name and a JSON path, then send again.

For a stronger check, add a JSON assertion that `$.region` equals North. In Tree, right-click the value to copy its path, test it or capture it. Look for the pass count beside the response.

Captures write to the active environment or fall back to the collection. Mark sensitive captures secret. If a subsequent request uses an old value, check the environment and rerun the producing request.

## Compare saved responses

[Watch the clip](clips/history.mp4) · 29 seconds · Walkthrough · Available in 0.1.19

Send the same saved request twice after editing the sample body. Select one response in History and choose the other for comparison. Check the sent request as well as the body.

1. Check the status and JSON returned by the server.
2. Use Tree to inspect the structure before comparing versions.
3. Open History. Choose a second response under Compare with.

History keeps up to 20 responses per request, with status, timing, headers, sent request details and up to 128 KB of the body. Use the same saved request on both sends.

If comparison is unavailable, confirm that two responses exist on that request. For a large body, save the response separately before relying on a complete comparison.

## Run a request collection

[Watch the clip](clips/runner.mp4) · 31 seconds · Walkthrough · Available in 0.1.19

Order requests so that producers precede consumers. A missing capture on the first request can cause multiple later failures. Rerun a small folder first.

1. Select the collection or folder to exercise.
2. Choose Run. Check iterations, delay and Stop at the first failure.
3. Read each result. Export JSON or JUnit XML for the test report.

Run a folder first. Check iterations and delay, and enable stopping on the first failure while diagnosing dependent requests. Read the first failing check before investigating later missing-variable errors.

A collection can contain writes. Inspect methods and destinations first. Captured values survive a run, so restore any environment values that you changed for the exercise.

## Repeat a run for rows of data

[Watch the clip](clips/data.mp4) · 28 seconds · Walkthrough · Requires a newer build than 0.1.19

Use [regions.csv](examples/regions.csv). The sample checks expectedStatus against the same endpoint twice. The preview shows region as unused. To vary the query too, save `?region={{region}}` on the request first.

1. In the runner, use Browse on the Data row.
2. Check the two rows and the unused column notice before Run.
3. Verify both row results and the expected 200 statuses.

[regions.csv](examples/regions.csv) supplies North and West. Row values override the environment and collection. A capture made earlier in that pass can override a row. The expectedStatus column checks each response.

Review the first 20 rows before running. Limit the range or rerun the previously failed rows. Files are limited to 10 MB and runs to 1,000 rows. A malformed file reports the line to inspect.

## Check responses against a contract

[Watch the clip](clips/contract.mp4) · 31 seconds · Walkthrough · Requires a newer build than 0.1.19

Start with recorded responses. A missing history entry means there is no evidence for that operation yet. After sending a sample request, check again and inspect the schema findings.

1. Choose the collection, its OpenAPI document and latest history.
2. Check before sending. The report flags a missing response.
3. After a local send, check again. The example now passes.

Choose the history option for a check that sends no traffic. Review matching by HTTP method and path, then status, content type, required headers and JSON shape. Each finding can include a JSON pointer.

An uncalled operation is a coverage gap. A missing history item is different from a schema violation. For a fresh check, review the write-request option before sending anything. Export Markdown or JSON.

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

## Set up OAuth for a request

[Watch the clip](clips/oauth.mp4) · 30 seconds · Setup tour · Available in 0.1.19

Use the grant and registered redirect address provided for your development client. The clip covers the setup form only. Keep tokens and client secrets out of examples.

1. Open Auth. Check whether the collection supplies credentials.
2. Choose OAuth 2.0 and the grant required by your provider.
3. Check the authorization URL before requesting a token.

Match the client registration and grant, including the redirect URL for authorization code with PKCE. **Get new token** starts authorization. The browser flow waits for one local callback for up to five minutes.

If the browser succeeds but the IDE times out, verify the registered callback and port. Check scopes separately from token expiry. Keep credential copying disabled when sharing a request.

## Generate C# from JSON

[Watch the clip](clips/models.mp4) · 27 seconds · Walkthrough · Available in 0.1.19

Use the mock response as input. Choose the target project’s serializer and C# version. One sample cannot show every nullable or optional field, so check the result against a second response.

1. Inspect the JSON you want to model.
2. Choose Generate C#, select JSON sample and name the type Order.
3. Check property types and record syntax before saving.

Use `{"id":104,"region":"North","paid":true}` as a JSON sample. Select a namespace, serializer and supported C# version. Check collection types, optional members and generated JSON property names.

Choose OpenAPI schemas when the contract already describes optional fields. Check for existing filenames before saving. Build the project and deserialize a second sample to verify the mapping.
