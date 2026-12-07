namespace PharmacyERP.Api.Middleware;

/// <summary>
/// Enforces Cloud vs. BranchLocal deployment route boundaries at the HTTP pipeline edge,
/// returning <c>404 NOT_FOUND</c> for Cloud-only endpoints (organizations, branch enrollment,
/// canonical feeds, offline sync, and Cloud-owned master/admin writes) on BranchLocal nodes and for
/// BranchLocal-only operational mutations (stock adjustments, POS sales orders, and sales returns)
/// on Cloud nodes.
/// </summary>
public class RuntimeModeGuardMiddleware
{
    private readonly RequestDelegate _next;

    public RuntimeModeGuardMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IRuntimeModeProvider runtimeModeProvider)
    {
        var path = (context.Request.Path.Value ?? string.Empty).TrimEnd('/');
        var method = context.Request.Method;
        var currentMode = runtimeModeProvider.CurrentMode;

        if (!path.StartsWith("/api/v1/canonical/capabilities", StringComparison.OrdinalIgnoreCase))
        {
            if (currentMode == ErpRuntimeMode.Cloud && IsBranchLocalOnlyMutation(path, method))
            {
                await WriteRouteNotAvailableAsync(context, "Branch-local inventory and sales mutations are forbidden on the Cloud runtime.");
                return;
            }

            if (currentMode == ErpRuntimeMode.BranchLocal && IsCloudOnlyEndpoint(path, method))
            {
                await WriteRouteNotAvailableAsync(context, "Cloud-only endpoints are not available on the BranchLocal runtime.");
                return;
            }
        }

        await _next(context);
    }

    private static bool IsBranchLocalOnlyMutation(string path, string method)
    {
        // Local node enrollment, status, manual sync, and Development reset endpoints exist exclusively
        // on BranchLocal deployments across ALL HTTP verbs (GET/POST/etc.).
        if (path.Equals("/api/v1/local-node", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/local-node/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Read queries (GET/HEAD/OPTIONS) on inventory and sales endpoints remain accessible on both Cloud and BranchLocal.
        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        {
            return false;
        }

        // Stock adjustments, POS sales orders, and sales returns mutate branch-local inventory and cash ledgers,
        // so writes are restricted strictly to BranchLocal runtimes per Blueprint §6 & §8.9.9.
        return path.StartsWith("/api/v1/inventory/adjustments", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/api/v1/sales-orders", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/api/v1/sales-returns", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCloudOnlyEndpoint(string path, string method)
    {
        // Endpoints owned exclusively by the Cloud hub across ALL HTTP verbs (provisioning,
        // canonical read/write feeds except /canonical/capabilities, branch enrollment, and offline sync).
        if (path.StartsWith("/api/v1/organizations", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/v1/canonical/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/v1/branch-enrollment", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/v1/sync", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method))
        {
            return false;
        }

        // Catalog & Identity administration writes (branches, enrollment tokens, users, employees),
        // self-service password changes, and inventory location master writes are owned exclusively by Cloud per Blueprint §8.9.9.
        return path.Equals("/api/v1/auth/change-password", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/api/v1/product-categories", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/api/v1/products", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/api/v1/inventory/locations", StringComparison.OrdinalIgnoreCase) ||
               path.EndsWith("/reorder-rule", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/api/v1/branches", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/api/v1/users", StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith("/api/v1/employees", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task WriteRouteNotAvailableAsync(HttpContext context, string message)
    {
        if (context.Response.HasStarted || context.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        context.Response.StatusCode = (int)HttpStatusCode.NotFound;
        context.Response.ContentType = "application/json";

        var traceId = context.Items["TraceId"]?.ToString() ?? context.TraceIdentifier ?? Guid.NewGuid().ToString();
        var errorBody = new ApiErrorBodyDto(ErrorCode.NOT_FOUND.ToString(), message, Array.Empty<ApiErrorDetailDto>(), traceId);
        var envelope = new ApiErrorEnvelopeDto(errorBody);

        var json = JsonSerializer.Serialize(envelope, DependencyInjection.ApiJsonSerializerOptions);
        await context.Response.WriteAsync(json, context.RequestAborted);
    }
}