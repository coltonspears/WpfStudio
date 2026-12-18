using WpfStudio.Api.Contract;

namespace WpfStudio.Api.Tests;

/// <summary>Descriptions the contract tests check against: a pet shop in OpenAPI 3.1 YAML, and an order service in OpenAPI 3.0 JSON.</summary>
internal static class ApiContractSamples
{
    public const string PetShop = """
        openapi: 3.1.0
        info:
          title: Pet shop
          version: "1.0"
        servers:
          - url: https://pets.example.test/v1
        paths:
          /pets:
            get:
              operationId: listPets
              summary: List the pets
              responses:
                "200":
                  description: The pets
                  headers:
                    X-Total-Count:
                      required: true
                      schema:
                        type: integer
                  content:
                    application/json:
                      schema:
                        type: array
                        items:
                          $ref: "#/components/schemas/Pet"
                default:
                  description: Something went wrong
                  content:
                    application/problem+json:
                      schema:
                        $ref: "#/components/schemas/Problem"
            post:
              operationId: addPet
              summary: Add a pet
              responses:
                "201":
                  description: Added
                  content:
                    application/json:
                      schema:
                        $ref: "#/components/schemas/Pet"
          /pets/mine:
            get:
              operationId: myPets
              summary: The pets of the signed-in owner
              responses:
                "200":
                  description: The pets
                  content:
                    application/json:
                      schema:
                        type: array
                        items:
                          $ref: "#/components/schemas/Pet"
          /pets/{petId}:
            get:
              operationId: getPet
              summary: One pet
              responses:
                "200":
                  description: The pet
                  content:
                    application/json:
                      schema:
                        $ref: "#/components/schemas/Pet"
                "404":
                  description: No such pet
            delete:
              operationId: deletePet
              summary: Remove a pet
              responses:
                "204":
                  description: Removed
          /pets/{petId}/photo:
            get:
              operationId: petPhoto
              deprecated: true
              responses:
                "200":
                  description: The photo
                  content:
                    image/png: {}
          /stores/{storeId}/inventory:
            get:
              operationId: inventory
              summary: Stock by kind
              responses:
                "2XX":
                  description: The stock
                  content:
                    application/json:
                      schema:
                        type: object
                        additionalProperties:
                          type: integer
                          minimum: 0
        components:
          schemas:
            Pet:
              type: object
              required: [id, name, kind]
              additionalProperties: false
              properties:
                id:
                  type: integer
                  format: int64
                  minimum: 1
                name:
                  type: string
                  minLength: 1
                  maxLength: 40
                kind:
                  type: string
                  enum: [cat, dog, bird]
                tag:
                  type: [string, "null"]
                born:
                  type: string
                  format: date
                code:
                  type: string
                  pattern: "^[A-Z]{3}-[0-9]{3}$"
                adoptionForm:
                  type: string
                  writeOnly: true
            Problem:
              type: object
              required: [title]
              properties:
                title:
                  type: string
                status:
                  type: integer
        """;

    public const string Orders = """
        {
          "openapi": "3.0.3",
          "info": { "title": "Orders", "version": "2" },
          "servers": [ { "url": "/api" } ],
          "paths": {
            "/orders/{orderId}": {
              "get": {
                "operationId": "getOrder",
                "responses": {
                  "200": { "description": "An order", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Order" } } } }
                }
              }
            },
            "/payments/{paymentId}": {
              "get": {
                "operationId": "getPayment",
                "responses": {
                  "200": { "description": "A payment", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Payment" } } } }
                }
              }
            }
          },
          "components": {
            "schemas": {
              "Order": {
                "type": "object",
                "required": [ "id", "placedAt", "total" ],
                "properties": {
                  "id": { "type": "string", "format": "uuid" },
                  "placedAt": { "type": "string", "format": "date-time" },
                  "total": { "type": "number", "minimum": 0, "exclusiveMinimum": true },
                  "note": { "type": "string", "nullable": true },
                  "contact": { "type": "string", "format": "email" },
                  "receipt": { "type": "string", "format": "uri" }
                }
              },
              "Payment": {
                "oneOf": [ { "$ref": "#/components/schemas/Card" }, { "$ref": "#/components/schemas/Transfer" } ],
                "discriminator": { "propertyName": "method", "mapping": { "card": "#/components/schemas/Card", "transfer": "Transfer" } }
              },
              "Card": {
                "type": "object",
                "required": [ "method", "last4" ],
                "properties": { "method": { "type": "string" }, "last4": { "type": "string", "pattern": "^[0-9]{4}$" } }
              },
              "Transfer": {
                "type": "object",
                "required": [ "method", "account" ],
                "properties": { "method": { "type": "string" }, "account": { "type": "string", "minLength": 8 } }
              }
            }
          }
        }
        """;

    public static ApiContractDocument PetShopDocument() => ApiContractDocument.Parse(PetShop, "petshop.yaml");
    public static ApiContractDocument OrdersDocument() => ApiContractDocument.Parse(Orders, "orders.json");

    /// <summary>A description with one GET operation whose 200 response has the given schema, and the given components.</summary>
    public static ApiContractDocument WithSchema(string schema, string version = "3.1.0", string components = "{}") => ApiContractDocument.Parse(
        """{"openapi":""" + "\"" + version + "\"" + ""","info":{"title":"t","version":"1"},"paths":{"/x":{"get":{"responses":{"200":{"description":"ok","content":{"application/json":{"schema":"""
        + schema + """}}}}}}},"components":{"schemas":""" + components + "}}", "test.json");

    /// <summary>What checking a 200 JSON response with <paramref name="body"/> against the only operation finds.</summary>
    public static IReadOnlyList<ApiContractFinding> Check(ApiContractDocument document, string body, int maxFindings = 100) =>
        new ApiContractChecker(document).Check(document.OperationList[0], "GET", Json(body), maxFindings).Findings;

    public static IReadOnlyList<ApiContractFinding> Check(string schema, string body, string version = "3.1.0", string components = "{}") =>
        Check(WithSchema(schema, version, components), body);

    public static ApiContractResponse Json(string body, int status = 200, params (string Name, string Value)[] headers) =>
        new(status, "application/json", [.. headers.Select(header => new WpfStudio.Api.Models.KeyValue(header.Name, header.Value))], body, null);
}
