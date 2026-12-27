using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace PharmacyERP.Api.Swagger;

/// <summary>
/// Enriches enrolled-branch synchronization OpenAPI operations (<c>POST /api/v1/sync/operations</c>,
/// <c>GET /api/v1/sync/bootstrap</c>, and <c>GET /api/v1/sync/changes</c>) by marking the
/// <c>X-Branch-Enrollment-Token</c> header parameter required with its canonical description and string
/// schema, while ensuring Bearer JWT security requirements are cleared without emitting duplicate headers.
/// </summary>
internal sealed class BranchEnrollmentHeaderOperationFilter : IOperationFilter
{
    public const string HeaderName = "X-Branch-Enrollment-Token";

    private const string CanonicalHeaderDescription =
        "Required enrolled branch runtime credential issued by POST /api/v1/branch-enrollment. Authenticates the calling BranchLocal node and binds the request to its enrolled organization and branch.";

    private static readonly (string RelativePath, string HttpMethod)[] EnrolledBranchSyncRoutes =
    [
        ("api/v1/sync/operations", "POST"),
        ("api/v1/sync/bootstrap", "GET"),
        ("api/v1/sync/changes", "GET"),
        ("api/v1/sync/credential/refresh", "POST"),
        ("api/v1/sync/operations/status", "GET")
    ];

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var relativePath = (context.ApiDescription.RelativePath ?? string.Empty).Trim('/');
        var httpMethod = context.ApiDescription.HttpMethod ?? string.Empty;

        var isEnrolledBranchSyncRoute = EnrolledBranchSyncRoutes.Any(route =>
            string.Equals(route.RelativePath, relativePath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(route.HttpMethod, httpMethod, StringComparison.OrdinalIgnoreCase));

        if (!isEnrolledBranchSyncRoute)
        {
            return;
        }

        // Enrolled-branch sync routes authenticate via X-Branch-Enrollment-Token rather than user Bearer JWTs.
        operation.Security = new List<OpenApiSecurityRequirement>();
        operation.Parameters ??= new List<IOpenApiParameter>();

        var existingHeader = operation.Parameters
            .FirstOrDefault(parameter =>
                parameter.In == ParameterLocation.Header
                && string.Equals(parameter.Name, HeaderName, StringComparison.OrdinalIgnoreCase));

        if (existingHeader is OpenApiParameter existingOpenApiParameter)
        {
            existingOpenApiParameter.Name = HeaderName;
            existingOpenApiParameter.Required = true;
            existingOpenApiParameter.Description = CanonicalHeaderDescription;
            existingOpenApiParameter.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String
            };
            return;
        }

        if (existingHeader is null)
        {
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = HeaderName,
                In = ParameterLocation.Header,
                Required = true,
                Description = CanonicalHeaderDescription,
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String
                }
            });
        }
    }
}
