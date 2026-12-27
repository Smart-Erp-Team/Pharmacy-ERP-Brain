using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace PharmacyERP.Api.Swagger;

/// <summary>
/// Enriches Stage 2 OpenAPI schemas with domain-validated required properties, numeric/array/string bounds,
/// and typed <see cref="System.Text.Json.JsonElement"/> JSON object schemas without changing runtime 422 behavior (GA-032).
/// </summary>
internal sealed class Stage2ContractSchemaFilter : ISchemaFilter
{
    private const string OptionalIdempotencyDescription =
        "Optional when the Idempotency-Key HTTP header is provided (max 100 characters).";

    public void Apply(IOpenApiSchema schemaInterface, SchemaFilterContext context)
    {
        if (schemaInterface is not OpenApiSchema schema || schema.Properties is null)
        {
            return;
        }

        switch (context.Type.Name)
        {
            case "BootstrapCategoryDto":
                SetProp(schema, "code", p => p.MaxLength = 30);
                break;

            case "CancelSalesOrderRequest":
                SetProp(schema, "reason", p => p.MaxLength = 500);
                EnrichOptionalIdempotencyKey(schema);
                break;

            case "ChangePasswordRequest":
                EnrichOptionalIdempotencyKey(schema);
                break;

            case "CompleteSalesOrderRequest":
                SetRequired(schema, "cash_tendered_amount");
                SetProp(schema, "cash_tendered_amount", p => { p.Minimum = "0"; p.ExclusiveMinimum = "0"; });
                SetProp(schema, "method", p => p.Default = JsonValue.Create("CASH"));
                SetProp(schema, "note", p => p.MaxLength = 500);
                EnrichOptionalIdempotencyKey(schema);
                break;

            case "CreateSalesOrderRequest":
                SetRequired(schema, "branch_id", "lines");
                SetProp(schema, "lines", p => { p.MinItems = 1; p.MaxItems = 200; });
                EnrichOptionalIdempotencyKey(schema);
                break;

            case "CreateSalesReturnRequest":
                SetRequired(schema, "invoice_id", "lines", "reason_code");
                SetProp(schema, "lines", p => { p.MinItems = 1; p.MaxItems = 200; });
                SetProp(schema, "reason_code", p => { p.MinLength = 1; p.MaxLength = 40; });
                SetProp(schema, "issue_cash_refund", p => p.Default = JsonValue.Create(true));
                SetProp(schema, "refund_method", p => p.Default = JsonValue.Create("CASH"));
                EnrichOptionalIdempotencyKey(schema);
                break;

            case "ReplaceSalesOrderLinesRequest":
                SetRequired(schema, "lines");
                SetProp(schema, "lines", p => { p.MinItems = 1; p.MaxItems = 200; });
                EnrichOptionalIdempotencyKey(schema);
                break;

            case "ParkSyncOperationRequest":
                SetRequired(schema, "reason");
                SetProp(schema, "reason", p => { p.MinLength = 3; p.MaxLength = 500; });
                break;

            case "RetrySyncOperationRequest":
                SetRequired(schema, "reason");
                SetProp(schema, "reason", p => { p.MinLength = 3; p.MaxLength = 500; });
                break;

            case "SalesOrderLineRequest":
                SetRequired(schema, "product_id", "product_uom_id", "entered_qty");
                SetProp(schema, "entered_qty", p => { p.Minimum = "0"; p.ExclusiveMinimum = "0"; });
                break;

            case "SalesReturnLineRequest":
                SetRequired(schema, "invoice_line_id", "disposition");
                SetProp(schema, "quantity_base", p => { p.Minimum = "0"; p.ExclusiveMinimum = "0"; });
                SetProp(schema, "entered_qty", p => { p.Minimum = "0"; p.ExclusiveMinimum = "0"; });
                break;

            case "SettleSalesReturnRefundRequest":
                SetProp(schema, "refund_method", p => p.Default = JsonValue.Create("CASH"));
                SetProp(schema, "note", p => p.MaxLength = 500);
                EnrichOptionalIdempotencyKey(schema);
                break;

            case "SyncChangeItemDto":
                SetProp(schema, "payload", p =>
                {
                    p.Type = JsonSchemaType.Object;
                    p.AdditionalPropertiesAllowed = true;
                });
                break;

            case "SyncOperationBatchRequest":
                SetRequired(schema, "organization_id", "branch_id", "operations");
                SetProp(schema, "operations", p => { p.MinItems = 1; p.MaxItems = 100; });
                break;

            case "SyncOperationItemRequest":
                SetRequired(
                    schema,
                    "operation_id",
                    "branch_sequence",
                    "operation_type",
                    "payload_version",
                    "payload_hash",
                    "payload",
                    "created_at");
                SetProp(schema, "branch_sequence", p => p.Minimum = "1");
                SetProp(schema, "payload_version", p => p.Minimum = "1");
                SetProp(schema, "payload_hash", p =>
                {
                    p.MinLength = 64;
                    p.MaxLength = 64;
                    p.Pattern = "^[0-9a-f]{64}$";
                });
                SetProp(schema, "payload", p =>
                {
                    p.Type = JsonSchemaType.Object;
                    p.AdditionalPropertiesAllowed = true;
                    p.Description =
                        "Versioned v1 canonical JSON payload (CompleteSalesOrderSyncPayloadV1, PostSalesReturnSyncPayloadV1, SettleSalesReturnRefundSyncPayloadV1, or PostInventoryAdjustmentSyncPayloadV1).";
                });
                break;
        }
    }

    private static void SetRequired(OpenApiSchema schema, params string[] names)
    {
        schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            schema.Required.Add(name);
        }
    }

    private static void SetProp(OpenApiSchema schema, string propertyName, Action<OpenApiSchema> configure)
    {
        if (schema.Properties is not null
            && schema.Properties.TryGetValue(propertyName, out var propInterface)
            && propInterface is OpenApiSchema propSchema)
        {
            configure(propSchema);
        }
    }

    private static void EnrichOptionalIdempotencyKey(OpenApiSchema schema)
    {
        schema.Required?.Remove("idempotency_key");
        SetProp(schema, "idempotency_key", p =>
        {
            p.Type = JsonSchemaType.String | JsonSchemaType.Null;
            p.MaxLength = 100;
            p.Description = OptionalIdempotencyDescription;
        });
    }
}

/// <summary>
/// Enriches Stage 2 query parameter requiredness and min/max bounds to match controller/service validation (GA-032).
/// </summary>
internal sealed class Stage2ContractOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.Parameters is null || operation.Parameters.Count == 0)
        {
            return;
        }

        var relativePath = (context.ApiDescription.RelativePath ?? string.Empty).Trim('/');
        var httpMethod = context.ApiDescription.HttpMethod ?? string.Empty;

        if (!string.Equals(httpMethod, "GET", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (relativePath is "api/v1/sync/bootstrap" or "api/v1/sync/changes" or "api/v1/sync/operations/status" or "api/v1/sales-returns/eligible-approvers")
        {
            UpdateQueryParam(operation, "branch_id", (param, _) => param.Required = true);
            if (relativePath == "api/v1/sync/changes")
            {
                UpdateQueryParam(operation, "limit", (_, schema) =>
                {
                    schema.Minimum = "1";
                    schema.Maximum = "200";
                });
            }
        }
        else if (relativePath == "api/v1/products/resolve-barcode")
        {
            UpdateQueryParam(operation, "code", (param, schema) =>
            {
                param.Required = true;
                schema.MinLength = 1;
                schema.MaxLength = 300;
            });
        }
        else if (relativePath is "api/v1/canonical/sales" or "api/v1/canonical/orders" or "api/v1/canonical/returns")
        {
            UpdateQueryParam(operation, "limit", (_, schema) =>
            {
                schema.Minimum = "1";
                schema.Maximum = "1000";
            });
        }
        else if (relativePath is "api/v1/sales-orders" or "api/v1/sales-invoices" or "api/v1/sales-returns")
        {
            UpdateQueryParam(operation, "page", (_, schema) => schema.Minimum = "1");
            UpdateQueryParam(operation, "page_size", (_, schema) =>
            {
                schema.Minimum = "1";
                schema.Maximum = "200";
            });

            if (relativePath == "api/v1/sales-invoices")
            {
                UpdateQueryParam(operation, "invoice_no", (_, schema) => schema.MaxLength = 40);
            }
        }
        else if (relativePath == "api/v1/sales-invoices/summary")
        {
            UpdateQueryParam(operation, "invoice_no", (_, schema) => schema.MaxLength = 40);
        }
    }

    private static void UpdateQueryParam(
        OpenApiOperation operation,
        string name,
        Action<OpenApiParameter, OpenApiSchema> configure)
    {
        var param = operation.Parameters?
            .OfType<OpenApiParameter>()
            .FirstOrDefault(p =>
                p.In == ParameterLocation.Query
                && string.Equals(p.Name, name, StringComparison.Ordinal));

        if (param?.Schema is OpenApiSchema schema)
        {
            configure(param, schema);
        }
    }
}
