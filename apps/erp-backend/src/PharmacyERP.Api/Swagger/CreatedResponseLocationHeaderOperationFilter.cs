using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace PharmacyERP.Api.Swagger;

/// <summary>
/// Attaches the canonical <c>Location</c> response header schema to every <c>201 Created</c>
/// operation so OpenAPI v1 matches <c>ApiResultMapper.ToCreatedResult</c> (GA-033).
/// </summary>
internal sealed class CreatedResponseLocationHeaderOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (operation.Responses is null
            || !operation.Responses.TryGetValue("201", out var createdResponseInterface)
            || createdResponseInterface is not OpenApiResponse createdResponse)
        {
            return;
        }

        createdResponse.Headers ??= new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal);
        if (!createdResponse.Headers.ContainsKey("Location"))
        {
            createdResponse.Headers["Location"] = new OpenApiHeader
            {
                Description = "Relative URL of the newly created resource.",
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String
                }
            };
        }
    }
}
