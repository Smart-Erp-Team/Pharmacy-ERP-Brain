using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using PharmacyERP.Application.Features.Identity.Common;

namespace PharmacyERP.IntegrationTests.Api;

/// <summary>
/// Automated contract-completeness and drift tests ensuring:
/// (1) <c>contracts/openapi.v1.json</c> exactly matches live <c>/swagger/v1/swagger.json</c>,
/// (2) 100% of live HTTP endpoints (76 Stage 1+2 baseline + incremental Stage 3 endpoints) exist,
/// (3) every non-204 response defines a concrete JSON schema, and
/// (4) <c>contracts/schemas/canonical-capabilities.schema.json</c>, <c>api-error-envelope.schema.json</c>,
/// and repo-root <c>contracts/openapi.erp.yaml</c> stay synchronized with live runtime contracts.
/// </summary>
public sealed class ContractsArtifactSyncTests : IClassFixture<WebApplicationFactory<PharmacyERP.Api.Program>>
{
    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly (string Path, string Method)[] ExpectedStage1And2Endpoints =
    [
        // JWKS (1)
        ("/.well-known/jwks.json", "get"),

        // Auth (5)
        ("/api/v1/auth/login", "post"),
        ("/api/v1/auth/refresh", "post"),
        ("/api/v1/auth/logout", "post"),
        ("/api/v1/auth/change-password", "post"),
        ("/api/v1/auth/me", "get"),

        // Organizations (1)
        ("/api/v1/organizations", "post"),

        // Branches & Enrollment (6)
        ("/api/v1/branches", "get"),
        ("/api/v1/branches", "post"),
        ("/api/v1/branches/{id}", "get"),
        ("/api/v1/branches/{id}", "patch"),
        ("/api/v1/branches/{branchId}/enrollment-tokens", "post"),
        ("/api/v1/branch-enrollment", "post"),

        // Users (6)
        ("/api/v1/users", "get"),
        ("/api/v1/users", "post"),
        ("/api/v1/users/{id}", "get"),
        ("/api/v1/users/{id}", "patch"),
        ("/api/v1/users/{id}/password-reset", "post"),
        ("/api/v1/users/{id}/revoke-sessions", "post"),

        // Employees (4)
        ("/api/v1/employees", "get"),
        ("/api/v1/employees", "post"),
        ("/api/v1/employees/{id}", "get"),
        ("/api/v1/employees/{id}", "patch"),

        // Product Categories (4)
        ("/api/v1/product-categories", "get"),
        ("/api/v1/product-categories", "post"),
        ("/api/v1/product-categories/{id}", "get"),
        ("/api/v1/product-categories/{id}", "patch"),

        // Products & UOMs (8)
        ("/api/v1/products", "get"),
        ("/api/v1/products/resolve-barcode", "get"),
        ("/api/v1/products", "post"),
        ("/api/v1/products/{id}", "get"),
        ("/api/v1/products/{id}", "patch"),
        ("/api/v1/products/{id}/uoms", "get"),
        ("/api/v1/products/{id}/uoms", "post"),
        ("/api/v1/products/{id}/uoms/{uomId}", "patch"),

        // Reorder Rules (2)
        ("/api/v1/branches/{branchId}/products/{productId}/reorder-rule", "get"),
        ("/api/v1/branches/{branchId}/products/{productId}/reorder-rule", "put"),

        // Inventory Locations (3)
        ("/api/v1/inventory/locations", "get"),
        ("/api/v1/inventory/locations", "post"),
        ("/api/v1/inventory/locations/{id}", "patch"),

        // Inventory Queries & Adjustments (5)
        ("/api/v1/inventory/batches", "get"),
        ("/api/v1/inventory/balances", "get"),
        ("/api/v1/inventory/summary", "get"),
        ("/api/v1/inventory/transactions", "get"),
        ("/api/v1/inventory/adjustments", "post"),

        // Canonical Discovery, Catalog, Inventory & Stage 2 Sales Feeds (8)
        ("/api/v1/canonical/capabilities", "get"),
        ("/api/v1/canonical/products", "get"),
        ("/api/v1/canonical/configuration/products", "post"),
        ("/api/v1/canonical/configuration/reorder-rules", "put"),
        ("/api/v1/canonical/inventory", "get"),
        ("/api/v1/canonical/sales", "get"),
        ("/api/v1/canonical/orders", "get"),
        ("/api/v1/canonical/returns", "get"),

        // Offline Sync (8: 4 core + 4 conflict admin & reconciliation)
        ("/api/v1/sync/operations", "post"),
        ("/api/v1/sync/operations/{operationId}/retry", "post"),
        ("/api/v1/sync/operations/{operationId}/discard", "post"),
        ("/api/v1/sync/conflicts", "get"),
        ("/api/v1/sync/reconciliations", "get"),
        ("/api/v1/sync/reconciliations/{reconciliationId}/resolve", "post"),
        ("/api/v1/sync/bootstrap", "get"),
        ("/api/v1/sync/changes", "get"),

        // POS Sales Drafts, Orders, Invoice Queries, Checkout & Sales Returns (14)
        ("/api/v1/sales-orders", "post"),
        ("/api/v1/sales-orders", "get"),
        ("/api/v1/sales-orders/{id}", "get"),
        ("/api/v1/sales-orders/{id}/lines", "put"),
        ("/api/v1/sales-orders/{id}/cancel", "post"),
        ("/api/v1/sales-invoices", "get"),
        ("/api/v1/sales-invoices/summary", "get"),
        ("/api/v1/sales-invoices/{id}", "get"),
        ("/api/v1/sales-orders/{id}/complete", "post"),
        ("/api/v1/sales-returns", "post"),
        ("/api/v1/sales-returns", "get"),
        ("/api/v1/sales-returns/{id}", "get"),
        ("/api/v1/sales-returns/eligible-approvers", "get"),
        ("/api/v1/sales-returns/{id}/refund", "post"),

        // Workspace Dashboard (1)
        ("/api/v1/dashboard/overview", "get"),

        // BranchLocal Self-Enrollment & Local Node Control (4)
        ("/api/v1/local-node/status", "get"),
        ("/api/v1/local-node/activate", "post"),
        ("/api/v1/local-node/sync-now", "post"),
        ("/api/v1/local-node/reset", "post")
    ];

    private static readonly (string Path, string Method)[] ExpectedStage3Endpoints =
    [
        // Stage 3 Purchasing Supplier Catalog & Cloud Orders (YA3-07: 17 endpoints)
        ("/api/v1/suppliers", "get"),
        ("/api/v1/suppliers", "post"),
        ("/api/v1/suppliers/{id}", "get"),
        ("/api/v1/suppliers/{id}", "patch"),
        ("/api/v1/suppliers/{id}/status", "patch"),
        ("/api/v1/suppliers/{id}/products", "get"),
        ("/api/v1/suppliers/{id}/products/{productId}", "put"),
        ("/api/v1/suppliers/{id}/products/{productId}", "delete"),
        ("/api/v1/products/{id}/suppliers", "get"),
        ("/api/v1/purchase-orders", "get"),
        ("/api/v1/purchase-orders/summary", "get"),
        ("/api/v1/purchase-orders/{id}", "get"),
        ("/api/v1/purchase-orders", "post"),
        ("/api/v1/purchase-orders/{id}", "patch"),
        ("/api/v1/purchase-orders/{id}/cancel", "post"),
        ("/api/v1/purchase-orders/{id}/approve", "post"),
        ("/api/v1/purchase-orders/{id}/order", "post"),
        // Stage 3 Purchasing Receiving & Vendor Returns (EH3-07: 8 endpoints; YA3-07 & AS3-07 append here)
        ("/api/v1/purchase-orders/{id}/receive", "post"),
        ("/api/v1/purchase-orders/{id}/cancel-remaining", "post"),
        ("/api/v1/vendor-returns", "get"),
        ("/api/v1/vendor-returns/{id}", "get"),
        ("/api/v1/vendor-returns", "post"),
        ("/api/v1/vendor-returns/{id}", "patch"),
        ("/api/v1/vendor-returns/{id}/cancel", "post"),
        ("/api/v1/vendor-returns/{id}/post", "post"),
        ("/api/v1/canonical/suppliers", "get"),
        ("/api/v1/canonical/purchase-orders", "get"),
        ("/api/v1/canonical/purchase-orders/drafts", "post"),
        ("/api/v1/supplier-payments", "get"),
        ("/api/v1/supplier-payments", "post"),
        ("/api/v1/supplier-payments/{id}", "get")
    ];

    private static readonly (string Path, string Method)[] ExpectedSyncHardeningEndpoints =
    [
        // Offline Sync Hardening (credential refresh, operations status lookup, manual park, local-node reauthorize)
        ("/api/v1/sync/credential/refresh", "post"),
        ("/api/v1/sync/operations/status", "get"),
        ("/api/v1/sync/operations/{operationId}/park", "post"),
        ("/api/v1/local-node/reauthorize", "post")
    ];

    private static readonly (string Path, string Method)[] ExpectedLiveEndpoints =
    [
        .. ExpectedStage1And2Endpoints,
        .. ExpectedStage3Endpoints,
        .. ExpectedSyncHardeningEndpoints
    ];

    private readonly WebApplicationFactory<PharmacyERP.Api.Program> _factory;

    public ContractsArtifactSyncTests(WebApplicationFactory<PharmacyERP.Api.Program> factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task OpenApiV1Artifact_MatchesLiveSwaggerExactly_CoversAllLiveEndpoints_AndHasConcreteSchemas()
    {
        await using var factory = CreateFactory("Cloud");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var swaggerResponse = await client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, swaggerResponse.StatusCode);

        var liveRawJson = await swaggerResponse.Content.ReadAsStringAsync();
        var liveNode = JsonNode.Parse(liveRawJson)
            ?? throw new InvalidOperationException("Live /swagger/v1/swagger.json returned null JSON.");
        var formattedLiveJson = liveNode.ToJsonString(IndentedJsonOptions) + Environment.NewLine;

        var contractsDir = ResolveContractsDirectory();
        var openApiPath = Path.Combine(contractsDir, "openapi.v1.json");

        if (string.Equals(Environment.GetEnvironmentVariable("UPDATE_OPENAPI_SNAPSHOT"), "true", StringComparison.OrdinalIgnoreCase))
        {
            Directory.CreateDirectory(contractsDir);
            await File.WriteAllTextAsync(openApiPath, formattedLiveJson);
        }

        Assert.True(File.Exists(openApiPath), $"Expected OpenAPI contract artifact at {openApiPath}");

        var artifactRawJson = await File.ReadAllTextAsync(openApiPath);
        var artifactNode = JsonNode.Parse(artifactRawJson)
            ?? throw new InvalidOperationException("contracts/openapi.v1.json could not be parsed.");

        // 1. Exact semantic equality between committed contracts/openapi.v1.json and live /swagger/v1/swagger.json
        Assert.True(
            JsonNode.DeepEquals(liveNode, artifactNode),
            "contracts/openapi.v1.json has drifted from live /swagger/v1/swagger.json. Regenerate it before committing.");

        // 2. Verify 100% of expected live endpoints exist with zero omissions and zero phantom operations
        using var doc = JsonDocument.Parse(artifactRawJson);
        var paths = doc.RootElement.GetProperty("paths");

        var actualEndpoints = new HashSet<(string Path, string Method)>();
        foreach (var pathProp in paths.EnumerateObject())
        {
            foreach (var methodProp in pathProp.Value.EnumerateObject())
            {
                if (methodProp.Name is "get" or "post" or "put" or "patch" or "delete")
                {
                    actualEndpoints.Add((pathProp.Name, methodProp.Name));
                }
            }
        }

        Assert.Equal(ExpectedLiveEndpoints.Length, actualEndpoints.Count);
        foreach (var expected in ExpectedLiveEndpoints)
        {
            Assert.True(
                actualEndpoints.Contains(expected),
                $"Missing endpoint in contracts/openapi.v1.json: {expected.Method.ToUpperInvariant()} {expected.Path}");
        }

        // 3. Verify every non-204 response across every operation defines a concrete response schema
        foreach (var pathProp in paths.EnumerateObject())
        {
            foreach (var methodProp in pathProp.Value.EnumerateObject())
            {
                if (methodProp.Name is not ("get" or "post" or "put" or "patch" or "delete"))
                {
                    continue;
                }

                var responses = methodProp.Value.GetProperty("responses");
                Assert.True(
                    responses.EnumerateObject().Any(),
                    $"Operation {methodProp.Name.ToUpperInvariant()} {pathProp.Name} defines no responses.");

                foreach (var responseProp in responses.EnumerateObject())
                {
                    if (string.Equals(responseProp.Name, "204", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Assert.True(
                        responseProp.Value.TryGetProperty("content", out var content) && content.EnumerateObject().Any(),
                        $"Operation {methodProp.Name.ToUpperInvariant()} {pathProp.Name} response {responseProp.Name} is missing a typed content schema.");

                    foreach (var mediaType in content.EnumerateObject())
                    {
                        Assert.True(
                            mediaType.Value.TryGetProperty("schema", out var schema) && schema.EnumerateObject().Any(),
                            $"Operation {methodProp.Name.ToUpperInvariant()} {pathProp.Name} response {responseProp.Name} ({mediaType.Name}) has an empty schema.");
                    }

                    // GA-033: Every 201 Created response MUST document headers.Location (string).
                    if (string.Equals(responseProp.Name, "201", StringComparison.Ordinal))
                    {
                        Assert.True(
                            responseProp.Value.TryGetProperty("headers", out var headers)
                            && headers.TryGetProperty("Location", out var locationHeader)
                            && locationHeader.TryGetProperty("schema", out var locSchema)
                            && string.Equals(locSchema.GetProperty("type").GetString(), "string", StringComparison.Ordinal),
                            $"Operation {methodProp.Name.ToUpperInvariant()} {pathProp.Name} 201 response must declare headers.Location with type=string.");
                    }
                }
            }
        }

        // 4. Verify all wire enums are present as string-only enum schemas
        var schemas = doc.RootElement.GetProperty("components").GetProperty("schemas");
        foreach (var enumType in new[]
        {
            typeof(UserRole),
            typeof(BranchScope),
            typeof(LocationType),
            typeof(BatchQualityStatus),
            typeof(InventoryTransactionType),
            typeof(InventoryTransactionStatus),
            typeof(CatalogConfigurationAction),
            typeof(ErpRuntimeMode),
            typeof(SyncOperationType),
            typeof(SyncDeliveryOutcome),
            typeof(SyncProcessingStatus),
            typeof(SyncConflictStatusFilter),
            typeof(SyncOperationStatusLookupOutcome),
            typeof(OrderChannel),
            typeof(PaymentMethod),
            typeof(SalesOrderStatus),
            typeof(SalesInvoiceStatus),
            typeof(SalesPaymentStatus),
            typeof(SalesReturnStatus),
            typeof(SalesRefundStatus),
            typeof(ReturnDisposition),
            typeof(InventoryStockStatusFilter),
            typeof(BarcodeFormatType),
            typeof(PurchaseOrderStatus),
            typeof(PurchaseOrderPaymentStatus),
            typeof(PurchaseOrderCreatedByType),
            typeof(VendorReturnStatus)
        })
        {
            var enumSchema = schemas.GetProperty(enumType.Name);
            Assert.Equal("string", enumSchema.GetProperty("type").GetString());
            var schemaValues = enumSchema.GetProperty("enum").EnumerateArray().Select(e => e.GetString()).ToArray();
            var expectedValues = Enum.GetNames(enumType);
            Assert.Equal(expectedValues, schemaValues);
        }

        // 5. Verify Bearer JWT security scheme and ApiErrorEnvelopeDto + JwksDocument exist
        var bearerScheme = doc.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearerScheme.GetProperty("type").GetString());
        Assert.Equal("bearer", bearerScheme.GetProperty("scheme").GetString());
        Assert.True(schemas.TryGetProperty("ApiErrorEnvelopeDto", out _));
        Assert.True(schemas.TryGetProperty("JwksDocument", out _));
        Assert.True(schemas.TryGetProperty("JwkKey", out _));

        // 6. Verify enrolled-branch sync routes require X-Branch-Enrollment-Token with empty security: []
        //    and /retry uses global Bearer JWT security without X-Branch-Enrollment-Token.
        foreach (var (syncPath, syncMethod) in new[]
        {
            ("/api/v1/sync/operations", "post"),
            ("/api/v1/sync/bootstrap", "get"),
            ("/api/v1/sync/changes", "get"),
            ("/api/v1/sync/credential/refresh", "post"),
            ("/api/v1/sync/operations/status", "get")
        })
        {
            var syncOp = paths.GetProperty(syncPath).GetProperty(syncMethod);
            Assert.True(syncOp.TryGetProperty("security", out var opSecurity));
            Assert.Equal(JsonValueKind.Array, opSecurity.ValueKind);
            Assert.Equal(0, opSecurity.GetArrayLength());

            var tokenHeaders = syncOp.GetProperty("parameters")
                .EnumerateArray()
                .Where(param =>
                    string.Equals(param.GetProperty("in").GetString(), "header", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(param.GetProperty("name").GetString(), "X-Branch-Enrollment-Token", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            var tokenHeader = Assert.Single(tokenHeaders);
            Assert.Equal("X-Branch-Enrollment-Token", tokenHeader.GetProperty("name").GetString());
            Assert.True(tokenHeader.GetProperty("required").GetBoolean());
            Assert.Equal("string", tokenHeader.GetProperty("schema").GetProperty("type").GetString());
        }

        var retryOp = paths.GetProperty("/api/v1/sync/operations/{operationId}/retry").GetProperty("post");
        Assert.False(retryOp.TryGetProperty("security", out _));
        Assert.Contains(doc.RootElement.GetProperty("security").EnumerateArray(), req => req.TryGetProperty("Bearer", out _));
        if (retryOp.TryGetProperty("parameters", out var retryParams))
        {
            Assert.DoesNotContain(
                retryParams.EnumerateArray(),
                param => string.Equals(param.GetProperty("name").GetString(), "X-Branch-Enrollment-Token", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task CanonicalCapabilitiesAndErrorEnvelopeSchemas_MatchLiveEndpointsAndErrorCodes()
    {
        var schemasDir = Path.Combine(ResolveContractsDirectory(), "schemas");
        var capabilitiesSchemaPath = Path.Combine(schemasDir, "canonical-capabilities.schema.json");
        var errorEnvelopeSchemaPath = Path.Combine(schemasDir, "api-error-envelope.schema.json");

        Assert.True(File.Exists(capabilitiesSchemaPath));
        Assert.True(File.Exists(errorEnvelopeSchemaPath));

        using var capSchemaDoc = JsonDocument.Parse(await File.ReadAllTextAsync(capabilitiesSchemaPath));
        var requiredCapProps = capSchemaDoc.RootElement.GetProperty("required")
            .EnumerateArray()
            .Select(x => x.GetString()!)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        var capSchemaProps = capSchemaDoc.RootElement.GetProperty("properties")
            .EnumerateObject()
            .Select(x => x.Name)
            .OrderBy(x => x, StringComparer.Ordinal)
            .ToArray();
        var allowedModes = capSchemaDoc.RootElement
            .GetProperty("properties")
            .GetProperty("runtime_mode")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(x => x.GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(new[] { "runtime_mode", "stage", "supported_reads", "supported_writes" }, requiredCapProps);
        Assert.Equal(requiredCapProps, capSchemaProps);

        // Validate live Cloud and BranchLocal /api/v1/canonical/capabilities responses against schema contract
        foreach (var (mode, expectedReadsCount, expectedWritesCount) in new[]
        {
            ("Cloud", 7, 3),
            ("BranchLocal", 0, 0)
        })
        {
            await using var factory = CreateFactory(mode, mode == "BranchLocal" ? Guid.NewGuid() : null);
            using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

            using var response = await client.GetAsync("/api/v1/canonical/capabilities");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var liveDoc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var livePropNames = liveDoc.RootElement.EnumerateObject()
                .Select(p => p.Name)
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(requiredCapProps, livePropNames);
            Assert.Equal(3, liveDoc.RootElement.GetProperty("stage").GetInt32());
            Assert.Contains(liveDoc.RootElement.GetProperty("runtime_mode").GetString()!, allowedModes);
            Assert.Equal(mode, liveDoc.RootElement.GetProperty("runtime_mode").GetString());
            Assert.Equal(expectedReadsCount, liveDoc.RootElement.GetProperty("supported_reads").GetArrayLength());
            Assert.Equal(expectedWritesCount, liveDoc.RootElement.GetProperty("supported_writes").GetArrayLength());
        }

        // Validate api-error-envelope.schema.json covers all ErrorCode values + INTERNAL_SERVER_ERROR
        using var errSchemaDoc = JsonDocument.Parse(await File.ReadAllTextAsync(errorEnvelopeSchemaPath));
        var errorCodeEnum = errSchemaDoc.RootElement
            .GetProperty("properties")
            .GetProperty("error")
            .GetProperty("properties")
            .GetProperty("code")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(x => x.GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var liveErrorCode in Enum.GetNames<ErrorCode>())
        {
            Assert.Contains(liveErrorCode, errorCodeEnum);
        }

        Assert.Contains("INTERNAL_SERVER_ERROR", errorCodeEnum);
    }

    [Fact]
    public async Task RootContractsPackage_MatchesBackendArtifactsAndLiveRuntime()
    {
        var backendContractsDir = ResolveContractsDirectory();
        var rootContractsDir = Path.GetFullPath(Path.Combine(backendContractsDir, "..", "..", "..", "contracts"));
        Assert.True(Directory.Exists(rootContractsDir), $"Expected repo-root contracts directory at {rootContractsDir}");

        // 1. GA-010 & GA-011: Backend canonical-capabilities.schema.json is at Stage 3 (AS3-04);
        // repo-root contracts/ stays frozen until AH3-05 centrally synchronizes the monorepo contracts package.
        var capBackendPath = Path.Combine(backendContractsDir, "schemas", "canonical-capabilities.schema.json");
        var capRootPath = Path.Combine(rootContractsDir, "schemas", "canonical-capabilities.schema.json");
        var capBackendNode = JsonNode.Parse(await File.ReadAllTextAsync(capBackendPath))!;
        var capRootNode = JsonNode.Parse(await File.ReadAllTextAsync(capRootPath))!;
        var rootStage = capRootNode["properties"]!["stage"]!["const"]!.GetValue<int>();
        Assert.Contains(rootStage, new[] { 2, 3 });
        Assert.Equal(3, capBackendNode["properties"]!["stage"]!["const"]!.GetValue<int>());
        if (rootStage >= 3)
        {
            Assert.True(JsonNode.DeepEquals(capBackendNode, capRootNode), "Root canonical-capabilities.schema.json drifted from backend copy.");
        }
        else
        {
            // TODO(AH3-05): restore unconditional JsonNode.DeepEquals once repo-root contracts/ is synced to Stage 3.
            Assert.Equal(2, rootStage);
        }

        var errBackendPath = Path.Combine(backendContractsDir, "schemas", "api-error-envelope.schema.json");
        var errRootPath = Path.Combine(rootContractsDir, "schemas", "api-error-envelope.schema.json");
        var errBackendNode = JsonNode.Parse(await File.ReadAllTextAsync(errBackendPath))!;
        var errRootNode = JsonNode.Parse(await File.ReadAllTextAsync(errRootPath))!;
        Assert.True(JsonNode.DeepEquals(errBackendNode, errRootNode), "Root api-error-envelope.schema.json drifted from backend copy.");

        var rootErrorCodes = errRootNode["properties"]!["error"]!["properties"]!["code"]!["enum"]!
            .AsArray().Select(n => n!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        foreach (var liveCode in Enum.GetNames<ErrorCode>())
        {
            Assert.Contains(liveCode, rootErrorCodes);
        }

        Assert.Contains("INTERNAL_SERVER_ERROR", rootErrorCodes);

        // 2. GA-034: Validate auth fixture scopes against live IdentityScopeCatalog.For(...)
        var authPairDoc = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(rootContractsDir, "fixtures", "auth-token-pair.json")));
        var pairScopes = authPairDoc.RootElement.GetProperty("user").GetProperty("scopes")
            .EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Equal(IdentityScopeCatalog.For(UserRole.Pharmacist, BranchScope.ASSIGNED, ErpRuntimeMode.Cloud), pairScopes);

        var currentUserDoc = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(rootContractsDir, "fixtures", "current-user-context.json")));
        var currentScopes = currentUserDoc.RootElement.GetProperty("scopes")
            .EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Equal(IdentityScopeCatalog.For(UserRole.Admin, BranchScope.ALL, ErpRuntimeMode.Cloud), currentScopes);

        // 3. GA-046 & GA-047: Validate root schemas scope labeling and documentation counts
        var expectedLiveSchemas = new HashSet<string>(StringComparer.Ordinal)
        {
            "api-error-envelope.schema.json",
            "auth.json",
            "canonical-capabilities.schema.json",
            "canonical.json",
            "catalog.json",
            "common.json",
            "identity.json",
            "inventory.json",
            "sales.json",
            "sync.json"
        };
        var actualSchemaFiles = Directory.GetFiles(Path.Combine(rootContractsDir, "schemas"), "*.json")
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.Ordinal!);
        if (rootStage >= 3)
        {
            expectedLiveSchemas.Add("purchasing.json");
        }

        var nonLiveSchemas = actualSchemaFiles.Where(name => !expectedLiveSchemas.Contains(name!)).ToArray();
        if (rootStage == 2)
        {
            Assert.Equal(new[] { "purchasing.json" }, nonLiveSchemas);

            var rootReadme = await File.ReadAllTextAsync(Path.Combine(rootContractsDir, "README.md"));
            var rootFrontendMd = await File.ReadAllTextAsync(Path.Combine(rootContractsDir, "FRONTEND.md"));
            Assert.Contains("non-live Stage 3 preview draft", rootReadme, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("non-live Stage 3 preview draft", rootFrontendMd, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("supplier.json", rootReadme, StringComparison.Ordinal);
            Assert.Contains("purchase-order.json", rootReadme, StringComparison.Ordinal);
            Assert.Contains("vendor-return.json", rootReadme, StringComparison.Ordinal);
            Assert.Contains("27 body-bearing", rootReadme, StringComparison.Ordinal);
            Assert.Contains("27 body-bearing", rootFrontendMd, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(nonLiveSchemas);

            var rootReadme = await File.ReadAllTextAsync(Path.Combine(rootContractsDir, "README.md"));
            var rootFrontendMd = await File.ReadAllTextAsync(Path.Combine(rootContractsDir, "FRONTEND.md"));
            Assert.DoesNotContain("non-live Stage 3 preview draft", rootReadme, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("non-live Stage 3 preview draft", rootFrontendMd, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ZERO Live Stage 3", rootReadme, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ZERO Live Stage 3", rootFrontendMd, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("111", rootReadme, StringComparison.Ordinal);
            Assert.Contains("111", rootFrontendMd, StringComparison.Ordinal);

            foreach (var stage3Fixture in new[] { "supplier.json", "purchase-order.json", "vendor-return.json" })
            {
                var fixturePath = Path.Combine(rootContractsDir, "fixtures", stage3Fixture);
                Assert.True(File.Exists(fixturePath), $"Missing Stage 3 fixture {fixturePath}");
                using var fixtureDoc = JsonDocument.Parse(await File.ReadAllTextAsync(fixturePath));
                Assert.Equal(JsonValueKind.Object, fixtureDoc.RootElement.ValueKind);
            }
        }

        // 4. GA-018, GA-031, GA-032, GA-033, GA-047, GA-048: Stage-aware OpenAPI parity between openapi.v1.json and root openapi.erp.yaml.
        // While repo-root contracts remain locked at stage=2 (Wave 2 pre-AH3-05), verify 100% zero-regression parity for all 76
        // Stage 1+2 endpoints and 168 baseline schemas. Once AH3-05 flips root stage=3, enforce full 107-endpoint & schema parity.
        var v1Node = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(backendContractsDir, "openapi.v1.json")))!.AsObject();
        var erpRawYaml = await File.ReadAllTextAsync(Path.Combine(rootContractsDir, "openapi.erp.yaml"));
        var erpNode = ParseMinimalOpenApiYaml(erpRawYaml).AsObject();

        var v1Paths = v1Node["paths"]!.AsObject();
        var erpPaths = erpNode["paths"]!.AsObject();
        var rootHasSyncHardening = erpPaths.ContainsKey("/api/v1/sync/credential/refresh");
        var expectedBaselineRootEndpoints = rootStage == 2
            ? ExpectedStage1And2Endpoints
            : [.. ExpectedStage1And2Endpoints, .. ExpectedStage3Endpoints];
        var expectedRootEndpoints = rootHasSyncHardening ? ExpectedLiveEndpoints : expectedBaselineRootEndpoints;
        Assert.Equal(expectedRootEndpoints.Length, erpPaths.Sum(p => p.Value!.AsObject().Count(m => m.Key is "get" or "post" or "put" or "patch" or "delete")));

        var stage1Count = 0;
        var stage2CoreCount = 0;
        var stage2LocalNodeCount = 0;
        var stage3Count = 0;
        var created201Count = 0;

        foreach (var (path, method) in expectedRootEndpoints)
        {
            var opV1 = v1Paths[path]![method]!.AsObject();
            var responsesV1 = opV1["responses"]!.AsObject();
            if (responsesV1.TryGetPropertyValue("201", out var resp201V1))
            {
                created201Count++;
                var locationSchema = resp201V1!["headers"]?["Location"]?["schema"]?["type"]?.GetValue<string>();
                Assert.Equal("string", locationSchema);
            }

            if (rootStage == 2 && ExpectedStage3Endpoints.Contains((path, method)))
            {
                // Stage 3 live endpoints are tracked by the backend OpenAPI snapshot; root contracts are synchronized centrally in AH3-05.
                stage3Count++;
                continue;
            }

            if (ExpectedSyncHardeningEndpoints.Contains((path, method)) && !rootHasSyncHardening)
            {
                // Pending central repo-root contracts/ sync approval for Sync Hardening endpoints.
                continue;
            }

            var opErp = erpPaths[path]![method]!.AsObject();

            var xStage = opErp["x-stage"]!.GetValue<long>();
            var xSurface = opErp["x-surface"]?.GetValue<string>();
            var xRuntime = opErp["x-runtime"]!.GetValue<string>();
            Assert.Contains(xRuntime, new[] { "Cloud", "BranchLocal", "Both" });
            Assert.True(opErp["x-roles"] is JsonArray, $"Missing x-roles array on {method} {path}");
            if (ExpectedSyncHardeningEndpoints.Contains((path, method)))
            {
                // Sync Hardening endpoint present in root OpenAPI; verified below.
            }
            else if (xStage == 1) stage1Count++;
            else if (xStage == 2 && string.Equals(xSurface, "local-node", StringComparison.Ordinal)) stage2LocalNodeCount++;
            else if (xStage == 2) stage2CoreCount++;
            else if (xStage == 3 && rootStage >= 3)
            {
                Assert.Contains(xSurface, new[] { "purchasing", "canonical" });
                stage3Count++;
            }
            else Assert.Fail($"Unexpected x-stage={xStage} on {method} {path}");

            // Parameters parity (GA-032)
            var paramsV1 = (opV1["parameters"] as JsonArray ?? []).Select(p => p!.AsObject())
                .ToDictionary(p => (p["in"]!.GetValue<string>(), p["name"]!.GetValue<string>()));
            var paramsErp = (opErp["parameters"] as JsonArray ?? []).Select(p => p!.AsObject())
                .ToDictionary(p => (p["in"]!.GetValue<string>(), p["name"]!.GetValue<string>()));

            Assert.Equal(paramsV1.Keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2), paramsErp.Keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2));
            foreach (var key in paramsV1.Keys)
            {
                var req1 = paramsV1[key]["required"]?.GetValue<bool>() ?? false;
                var req2 = paramsErp[key]["required"]?.GetValue<bool>() ?? false;
                Assert.True(req1 == req2, $"Param required mismatch on {method} {path} {key}: v1={req1}, erp={req2}");
                AssertSemanticSchemaEqual(paramsV1[key]["schema"], paramsErp[key]["schema"], $"{method} {path} param {key}");
            }

            if (responsesV1.ContainsKey("201"))
            {
                var erpLocationSchema = opErp["responses"]?["201"]?["headers"]?["Location"]?["schema"]?["type"]?.GetValue<string>();
                Assert.Equal("string", erpLocationSchema);
            }

            // Responses key-set and requestBody parity (S3A-011).
            var responsesErp = opErp["responses"]!.AsObject();
            Assert.Equal(
                responsesV1.Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal),
                responsesErp.Select(r => r.Key).OrderBy(k => k, StringComparer.Ordinal));

            var hasRequestBodyV1 = opV1["requestBody"] is JsonObject;
            var hasRequestBodyErp = opErp["requestBody"] is JsonObject;
            Assert.True(
                hasRequestBodyV1 == hasRequestBodyErp,
                $"requestBody presence mismatch on {method} {path}: v1={hasRequestBodyV1}, erp={hasRequestBodyErp}");

            if (hasRequestBodyV1 && hasRequestBodyErp)
            {
                var bodyReqV1 = opV1["requestBody"]!["required"]?.GetValue<bool>() ?? false;
                var bodyReqErp = opErp["requestBody"]!["required"]?.GetValue<bool>() ?? false;
                Assert.True(
                    bodyReqV1 == bodyReqErp,
                    $"requestBody.required mismatch on {method} {path}: v1={bodyReqV1}, erp={bodyReqErp}");
            }
        }

        Assert.Equal(48, stage1Count);
        Assert.Equal(28, stage2CoreCount);
        Assert.Equal(4, stage2LocalNodeCount);
        if (rootStage == 2)
        {
            Assert.Equal(13, created201Count);
        }
        else
        {
            Assert.Equal(ExpectedStage3Endpoints.Length, stage3Count);
            Assert.Equal(18, created201Count);
        }

        // Local-node setup endpoints are strictly BranchLocal-only.
        foreach (var (localPath, localMethod) in new[]
        {
            ("/api/v1/local-node/status", "get"),
            ("/api/v1/local-node/activate", "post"),
            ("/api/v1/local-node/sync-now", "post"),
            ("/api/v1/local-node/reset", "post")
        })
        {
            Assert.Equal("BranchLocal", erpPaths[localPath]![localMethod]!["x-runtime"]!.GetValue<string>());
            Assert.Equal("local-node", erpPaths[localPath]![localMethod]!["x-surface"]!.GetValue<string>());
        }

        // GA-031: All 5 canonical GET routes include CanonicalReader
        foreach (var canonicalReadPath in new[]
        {
            "/api/v1/canonical/products",
            "/api/v1/canonical/inventory",
            "/api/v1/canonical/sales",
            "/api/v1/canonical/orders",
            "/api/v1/canonical/returns"
        })
        {
            var roles = erpPaths[canonicalReadPath]!["get"]!["x-roles"]!.AsArray()
                .Select(n => n!.GetValue<string>()).ToArray();
            Assert.Equal(new[] { "Admin", "Pharmacist", "CanonicalReader" }, roles);
        }

        // GA-018: Inventory location mutations are Cloud-only
        Assert.Equal("Cloud", erpPaths["/api/v1/inventory/locations"]!["post"]!["x-runtime"]!.GetValue<string>());
        Assert.Equal("Cloud", erpPaths["/api/v1/inventory/locations/{id}"]!["patch"]!["x-runtime"]!.GetValue<string>());

        if (rootStage >= 3)
        {
            Assert.Equal(3, erpPaths["/api/v1/canonical/capabilities"]!["get"]!["x-updated-in-stage"]!.GetValue<long>());

            foreach (var stage3CanonicalRead in new[] { "/api/v1/canonical/suppliers", "/api/v1/canonical/purchase-orders" })
            {
                var op = erpPaths[stage3CanonicalRead]!["get"]!;
                Assert.Equal("Cloud", op["x-runtime"]!.GetValue<string>());
                Assert.Equal("canonical", op["x-surface"]!.GetValue<string>());
                Assert.Equal(new[] { "Admin", "Pharmacist", "CanonicalReader" }, op["x-roles"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
            }

            var draftPoOp = erpPaths["/api/v1/canonical/purchase-orders/drafts"]!["post"]!;
            Assert.Equal("Cloud", draftPoOp["x-runtime"]!.GetValue<string>());
            Assert.Equal("canonical", draftPoOp["x-surface"]!.GetValue<string>());
            Assert.Equal(new[] { "Admin", "Pharmacist" }, draftPoOp["x-roles"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());

            foreach (var (branchLocalPath, branchLocalMethod) in new[]
            {
                ("/api/v1/purchase-orders/{id}/receive", "post"),
                ("/api/v1/purchase-orders/{id}/cancel-remaining", "post"),
                ("/api/v1/vendor-returns", "post"),
                ("/api/v1/vendor-returns/{id}", "patch"),
                ("/api/v1/vendor-returns/{id}/cancel", "post"),
                ("/api/v1/vendor-returns/{id}/post", "post")
            })
            {
                var op = erpPaths[branchLocalPath]![branchLocalMethod]!;
                Assert.Equal("BranchLocal", op["x-runtime"]!.GetValue<string>());
                Assert.Equal("purchasing", op["x-surface"]!.GetValue<string>());
                Assert.Equal(new[] { "Admin", "Pharmacist" }, op["x-roles"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
            }

            foreach (var (adminCloudPath, adminCloudMethod) in new[]
            {
                ("/api/v1/suppliers", "post"),
                ("/api/v1/suppliers/{id}", "patch"),
                ("/api/v1/suppliers/{id}/status", "patch"),
                ("/api/v1/suppliers/{id}/products/{productId}", "put"),
                ("/api/v1/suppliers/{id}/products/{productId}", "delete"),
                ("/api/v1/purchase-orders/{id}/approve", "post"),
                ("/api/v1/supplier-payments", "post")
            })
            {
                var op = erpPaths[adminCloudPath]![adminCloudMethod]!;
                Assert.Equal("Cloud", op["x-runtime"]!.GetValue<string>());
                Assert.Equal("purchasing", op["x-surface"]!.GetValue<string>());
                Assert.Equal(new[] { "Admin" }, op["x-roles"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
            }
        }

        // GA-032 & GA-047: Preserve shared Stage 1/2 schemas while backend-only Stage 3 schemas await central sync.
        var schemasV1 = v1Node["components"]!["schemas"]!.AsObject();
        var schemasErp = erpNode["components"]!["schemas"]!.AsObject();
        if (rootStage == 2)
        {
            Assert.Equal(168, schemasErp.Count);
            foreach (var schemaEntry in schemasErp)
            {
                Assert.True(
                    schemasV1.TryGetPropertyValue(schemaEntry.Key, out var v1Schema),
                    $"Stage 1+2 baseline schema '{schemaEntry.Key}' is missing from openapi.v1.json.");
                Assert.Contains($"#/components/schemas/{schemaEntry.Key}", erpRawYaml, StringComparison.Ordinal);

                if (schemaEntry.Key == "SyncBootstrapResponse")
                {
                    var backendBootstrapSchema = v1Schema!.DeepClone().AsObject();
                    var backendProps = backendBootstrapSchema["properties"]!.AsObject();
                    foreach (var propertyName in new[] { "suppliers", "purchase_orders", "supplier_payments", "vendor_returns" })
                    {
                        var property = backendProps[propertyName]!.AsObject();
                        Assert.Equal("array", property["type"]!.GetValue<string>());
                        Assert.DoesNotContain(propertyName, (backendBootstrapSchema["required"] as JsonArray ?? [])
                            .Select(n => n!.GetValue<string>()));
                        backendProps.Remove(propertyName);
                    }

                    AssertSemanticSchemaEqual(backendBootstrapSchema, schemaEntry.Value, "Stage 1/2 SyncBootstrapResponse fields");
                    continue;
                }

                if (schemaEntry.Key == "BootstrapInventoryTxnDto")
                {
                    var backendTxnSchema = v1Schema!.DeepClone().AsObject();
                    var backendProps = backendTxnSchema["properties"]!.AsObject();
                    foreach (var propertyName in new[] { "purchase_order_id", "vendor_return_id", "supplier_invoice_no" })
                    {
                        var property = backendProps[propertyName]!.AsObject();
                        Assert.Equal("string", property["type"]!.GetValue<string>());
                        Assert.True(property["nullable"]!.GetValue<bool>());
                        Assert.DoesNotContain(propertyName, (backendTxnSchema["required"] as JsonArray ?? [])
                            .Select(n => n!.GetValue<string>()));
                        backendProps.Remove(propertyName);
                    }

                    AssertSemanticSchemaEqual(backendTxnSchema, schemaEntry.Value, "Stage 1/2 BootstrapInventoryTxnDto fields");
                    continue;
                }

                if (schemaEntry.Key == "BootstrapInventoryTxnLineDto")
                {
                    var backendTxnLineSchema = v1Schema!.DeepClone().AsObject();
                    var backendProps = backendTxnLineSchema["properties"]!.AsObject();
                    foreach (var propertyName in new[] { "purchase_order_line_id", "vendor_return_line_id" })
                    {
                        var property = backendProps[propertyName]!.AsObject();
                        Assert.Equal("string", property["type"]!.GetValue<string>());
                        Assert.True(property["nullable"]!.GetValue<bool>());
                        Assert.DoesNotContain(propertyName, (backendTxnLineSchema["required"] as JsonArray ?? [])
                            .Select(n => n!.GetValue<string>()));
                        backendProps.Remove(propertyName);
                    }

                    AssertSemanticSchemaEqual(backendTxnLineSchema, schemaEntry.Value, "Stage 1/2 BootstrapInventoryTxnLineDto fields");
                    continue;
                }

                AssertSemanticSchemaEqual(v1Schema, schemaEntry.Value, $"schema {schemaEntry.Key}");
            }
        }
        else
        {
            var syncHardeningNewSchemas = new HashSet<string>(StringComparer.Ordinal)
            {
                "RefreshBranchCredentialResponse",
                "ReauthorizeLocalNodeRequest",
                "ReauthorizeLocalNodeResponse",
                "ParkSyncOperationRequest",
                "SyncParkOperationResponse",
                "SyncOperationStatusItemDto",
                "SyncOperationsStatusResponse",
                "SyncOperationStatusLookupOutcome"
            };

            var expectedV1SchemaKeys = rootHasSyncHardening
                ? schemasV1.Select(kv => kv.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray()
                : schemasV1.Select(kv => kv.Key).Where(k => !syncHardeningNewSchemas.Contains(k)).OrderBy(x => x, StringComparer.Ordinal).ToArray();

            Assert.Equal(
                expectedV1SchemaKeys,
                schemasErp.Select(kv => kv.Key).OrderBy(x => x, StringComparer.Ordinal).ToArray());

            foreach (var schemaKey in expectedV1SchemaKeys)
            {
                var v1Schema = schemasV1[schemaKey];
                var erpSchema = schemasErp[schemaKey];

                if (!rootHasSyncHardening)
                {
                    v1Schema = StripAdditiveSyncHardeningFieldsForRootParity(schemaKey, v1Schema);
                }

                AssertSemanticSchemaEqual(v1Schema, erpSchema, $"schema {schemaKey}");
            }

            foreach (var schemaKey in schemasErp.Select(kv => kv.Key))
            {
                Assert.Contains($"#/components/schemas/{schemaKey}", erpRawYaml, StringComparison.Ordinal);
            }
        }

        foreach (var stage3Schema in new[]
        {
            "CanonicalSupplierDto", "CanonicalSupplierDtoPagedResult", "CanonicalSupplierProductDto",
            "CanonicalPurchaseOrderDto", "CanonicalPurchaseOrderDtoPagedResult", "CanonicalPurchaseOrderLineDto",
            "CanonicalDraftPurchaseOrderLineRequest", "CanonicalDraftPurchaseOrderRequest",
            "CanonicalDraftPurchaseOrderResponse", "SupplierPaymentDto", "SupplierPaymentDtoPagedResult",
            "BootstrapSupplierDto", "BootstrapPurchaseOrderDto", "BootstrapPurchaseOrderLineDto",
            "BootstrapSupplierPaymentDto", "BootstrapVendorReturnDto", "BootstrapVendorReturnLineDto"
        })
        {
            Assert.Contains(stage3Schema, schemasV1.Select(kv => kv.Key));
        }
    }

    private static JsonNode? StripAdditiveSyncHardeningFieldsForRootParity(string schemaKey, JsonNode? v1Schema)
    {
        if (v1Schema is null) return null;

        // Pending central repo-root contracts/ sync approval: verify exact backwards-compatible parity
        // on all baseline fields while allowing strictly additive Sync Hardening fields and PARKED enum values.
        switch (schemaKey)
        {
            case "RedeemBranchEnrollmentResponse":
                return RemoveOptionalProperties(v1Schema, "issued_at");
            case "LocalNodeStatusDto":
                return RemoveOptionalProperties(
                    v1Schema,
                    "credential_expires_at",
                    "auth_failed",
                    "last_sync_error_code",
                    "last_sync_error_message",
                    "parked_outbox_count",
                    "conflict_halted");
            case "LocalNodeSyncNowResponse":
                return RemoveOptionalProperties(
                    v1Schema,
                    "auth_failed",
                    "last_sync_error_code",
                    "last_sync_error_message",
                    "parked_outbox_count");
            case "SyncDeliveryOutcome":
            case "SyncProcessingStatus":
            case "SyncConflictStatusFilter":
                return RemoveEnumValues(v1Schema, "PARKED");
            default:
                return v1Schema;
        }
    }

    private static JsonNode RemoveOptionalProperties(JsonNode schema, params string[] propertyNames)
    {
        var clone = schema.DeepClone().AsObject();
        if (clone["properties"] is JsonObject props)
        {
            foreach (var name in propertyNames)
            {
                Assert.True(props.ContainsKey(name), $"Expected additive property '{name}' on backend schema.");
                Assert.DoesNotContain(name, (clone["required"] as JsonArray ?? []).Select(n => n!.GetValue<string>()));
                props.Remove(name);
            }
        }

        return clone;
    }

    private static JsonNode RemoveEnumValues(JsonNode schema, params string[] valuesToRemove)
    {
        var clone = schema.DeepClone().AsObject();
        if (clone["enum"] is JsonArray arr)
        {
            var remaining = arr
                .Select(n => n!.GetValue<string>())
                .Where(v => !valuesToRemove.Contains(v, StringComparer.Ordinal))
                .Select(v => JsonValue.Create(v))
                .ToArray();
            clone["enum"] = new JsonArray(remaining);
        }

        return clone;
    }

    private static void AssertSemanticSchemaEqual(JsonNode? a, JsonNode? b, string context)
    {
        var na = NormalizeSchemaNode(a);
        var nb = NormalizeSchemaNode(b);
        Assert.True(
            JsonNode.DeepEquals(na, nb),
            $"Schema drift at {context}.\nopenapi.v1.json: {na?.ToJsonString()}\nopenapi.erp.yaml: {nb?.ToJsonString()}");
    }

    private static JsonNode? NormalizeSchemaNode(JsonNode? node)
    {
        if (node is null) return null;
        if (node is not JsonObject obj)
        {
            if (node is JsonArray arr)
            {
                return new JsonArray(arr.Select(NormalizeSchemaNode).ToArray());
            }

            return node.DeepClone();
        }

        var normalized = new JsonObject();
        foreach (var prop in obj.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            // Description text and default-true additionalProperties on open JsonElement objects are cosmetic.
            if (prop.Key is "description" or "additionalProperties" && prop.Value is JsonValue val && val.TryGetValue<bool>(out var boolVal) && boolVal)
            {
                continue;
            }

            if (prop.Key == "description")
            {
                continue;
            }

            if (prop.Key == "required" && prop.Value is JsonArray reqArr)
            {
                var sorted = reqArr.Select(x => x!.GetValue<string>()).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
                    .Select(x => JsonValue.Create(x)).ToArray();
                normalized["required"] = new JsonArray(sorted);
                continue;
            }

            normalized[prop.Key] = NormalizeSchemaNode(prop.Value);
        }

        return normalized;
    }

    private static JsonNode ParseMinimalOpenApiYaml(string yaml)
    {
        var lines = yaml.Replace("\r\n", "\n").Split('\n')
            .Select((raw, index) => (LineNumber: index + 1, Raw: raw))
            .Where(x => !string.IsNullOrWhiteSpace(x.Raw) && !x.Raw.TrimStart().StartsWith('#'))
            .ToList();

        var position = 0;
        var root = ParseBlock(lines, ref position, expectedIndent: 0);
        return root ?? new JsonObject();
    }

    private static JsonNode? ParseBlock(List<(int LineNumber, string Raw)> lines, ref int pos, int expectedIndent)
    {
        if (pos >= lines.Count) return null;
        var firstTrimmed = lines[pos].Raw.TrimStart();
        if (firstTrimmed.StartsWith("- ", StringComparison.Ordinal) || firstTrimmed == "-")
        {
            var array = new JsonArray();
            while (pos < lines.Count)
            {
                var indent = CountLeadingSpaces(lines[pos].Raw);
                var trimmed = lines[pos].Raw.TrimStart();
                if (indent < expectedIndent || !(trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed == "-"))
                {
                    break;
                }

                var afterDash = trimmed.Length > 2 ? trimmed[2..] : string.Empty;
                pos++;

                if (string.IsNullOrWhiteSpace(afterDash))
                {
                    var childIndent = pos < lines.Count ? CountLeadingSpaces(lines[pos].Raw) : indent + 2;
                    array.Add(childIndent > indent ? ParseBlock(lines, ref pos, childIndent) : null);
                }
                else if (TrySplitMappingEntry(afterDash, out var itemKey, out var itemVal))
                {
                    var itemObj = new JsonObject();
                    var inlineIndent = indent + 2;
                    AddMappingValue(lines, ref pos, inlineIndent, itemObj, itemKey, itemVal);
                    while (pos < lines.Count && CountLeadingSpaces(lines[pos].Raw) == inlineIndent && !lines[pos].Raw.TrimStart().StartsWith("- ", StringComparison.Ordinal))
                    {
                        var nextTrimmed = lines[pos].Raw.TrimStart();
                        if (!TrySplitMappingEntry(nextTrimmed, out var k, out var v)) break;
                        pos++;
                        AddMappingValue(lines, ref pos, inlineIndent, itemObj, k, v);
                    }

                    array.Add(itemObj);
                }
                else
                {
                    array.Add(ParseYamlScalar(afterDash));
                }
            }

            return array;
        }

        var map = new JsonObject();
        while (pos < lines.Count)
        {
            var indent = CountLeadingSpaces(lines[pos].Raw);
            var trimmed = lines[pos].Raw.TrimStart();
            if (indent < expectedIndent || trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed == "-")
            {
                break;
            }

            if (!TrySplitMappingEntry(trimmed, out var key, out var rawValue))
            {
                break;
            }

            pos++;
            AddMappingValue(lines, ref pos, indent, map, key, rawValue);
        }

        return map;
    }

    private static void AddMappingValue(
        List<(int LineNumber, string Raw)> lines,
        ref int pos,
        int currentIndent,
        JsonObject target,
        string key,
        string rawValue)
    {
        if (string.IsNullOrEmpty(rawValue))
        {
            // Check for indented nested block or same-indent sequence (- item)
            if (pos < lines.Count)
            {
                var nextIndent = CountLeadingSpaces(lines[pos].Raw);
                var nextTrimmed = lines[pos].Raw.TrimStart();
                if (nextIndent > currentIndent || (nextIndent == currentIndent && nextTrimmed.StartsWith("- ", StringComparison.Ordinal)))
                {
                    target[key] = ParseBlock(lines, ref pos, nextIndent);
                    return;
                }
            }

            target[key] = new JsonObject();
            return;
        }

        if (rawValue is "[]" or "{}")
        {
            target[key] = rawValue == "[]" ? new JsonArray() : new JsonObject();
            return;
        }

        // Fold unquoted multiline plain scalar continuations (e.g., long description strings)
        if (!rawValue.StartsWith('\'') && !rawValue.StartsWith('"'))
        {
            var combined = rawValue;
            while (pos < lines.Count)
            {
                var nextIndent = CountLeadingSpaces(lines[pos].Raw);
                var nextTrimmed = lines[pos].Raw.TrimStart();
                if (nextIndent <= currentIndent
                    || nextTrimmed.StartsWith("- ", StringComparison.Ordinal)
                    || TrySplitMappingEntry(nextTrimmed, out _, out _))
                {
                    break;
                }

                combined = $"{combined} {nextTrimmed}";
                pos++;
            }

            target[key] = ParseYamlScalar(combined);
            return;
        }

        target[key] = ParseYamlScalar(rawValue);
    }

    private static bool TrySplitMappingEntry(string trimmed, out string key, out string rawValue)
    {
        key = string.Empty;
        rawValue = string.Empty;
        var inSingleQuote = false;
        var inDoubleQuote = false;

        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (ch == '\'' && !inDoubleQuote) inSingleQuote = !inSingleQuote;
            else if (ch == '"' && !inSingleQuote) inDoubleQuote = !inDoubleQuote;
            else if (ch == ':' && !inSingleQuote && !inDoubleQuote && (i == trimmed.Length - 1 || trimmed[i + 1] == ' '))
            {
                key = UnquoteYaml(trimmed[..i].Trim());
                rawValue = i + 1 < trimmed.Length ? trimmed[(i + 1)..].Trim() : string.Empty;
                return true;
            }
        }

        return false;
    }

    private static JsonNode? ParseYamlScalar(string raw)
    {
        if (raw == "null" || raw == "~") return null;
        if (raw.StartsWith('\'') && raw.EndsWith('\'') && raw.Length >= 2)
        {
            return JsonValue.Create(raw[1..^1].Replace("''", "'", StringComparison.Ordinal));
        }

        if (raw.StartsWith('"') && raw.EndsWith('"') && raw.Length >= 2)
        {
            return JsonValue.Create(raw[1..^1]);
        }

        if (bool.TryParse(raw, out var boolVal)) return JsonNode.Parse(boolVal ? "true" : "false");
        if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal)) return JsonNode.Parse(longVal.ToString(CultureInfo.InvariantCulture));
        if (decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var decVal)) return JsonNode.Parse(decVal.ToString(CultureInfo.InvariantCulture));
        return JsonValue.Create(raw);
    }

    private static string UnquoteYaml(string s)
    {
        if (s.StartsWith('\'') && s.EndsWith('\'') && s.Length >= 2) return s[1..^1].Replace("''", "'", StringComparison.Ordinal);
        if (s.StartsWith('"') && s.EndsWith('"') && s.Length >= 2) return s[1..^1];
        return s;
    }

    private static int CountLeadingSpaces(string s)
    {
        var count = 0;
        while (count < s.Length && s[count] == ' ') count++;
        return count;
    }

    private WebApplicationFactory<PharmacyERP.Api.Program> CreateFactory(string runtimeMode, Guid? enrolledBranchId = null)
    {
        return _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=localhost;Database=erp_test_unused;Username=erp_app;Password=test-only");
            builder.UseSetting("Outbox:WorkerEnabled", "false");
            builder.UseSetting("Sync:WorkerEnabled", "false");
            builder.UseSetting("ERP_RUNTIME_MODE", runtimeMode);
            if (enrolledBranchId.HasValue)
            {
                builder.UseSetting("ENROLLED_BRANCH_ID", enrolledBranchId.Value.ToString());
            }

            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureTestServices(services =>
            {
                var startupChecks = services
                    .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(DatabaseSecurityStartupCheck))
                    .ToList();
                foreach (var descriptor in startupChecks)
                {
                    services.Remove(descriptor);
                }
            });
        });
    }

    private static string ResolveContractsDirectory()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "contracts");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(current.FullName, "PharmacyERP.sln")))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate apps/erp-backend/contracts directory from test base path.");
    }
}
