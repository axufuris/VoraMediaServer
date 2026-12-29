using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.Swagger;
using Swashbuckle.AspNetCore.SwaggerGen;
using Vora.Api.Authentication;
using Vora.Application.Integrations;

namespace Vora.Api.Endpoints;

public static class PublicApiDescription
{
    public const string SecuritySchemeName = "ApiKey";
    public const string Title = "Vora API";

    public static bool Includes(string documentName, ApiDescription api) =>
        documentName != PublicApiEndpoints.DocumentName
        || (api.RelativePath ?? string.Empty).StartsWith(PublicApi.BasePath.TrimStart('/') + "/", StringComparison.OrdinalIgnoreCase);

    public static async Task WriteAsync(HttpContext context, ISwaggerProvider swagger)
    {
        var document = swagger.GetSwagger(PublicApiEndpoints.DocumentName);
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_0, context.RequestAborted);
        await context.Response.WriteAsync(json, context.RequestAborted);
    }

    public sealed class SecurityFilter : IDocumentFilter
    {
        public void Apply(OpenApiDocument document, DocumentFilterContext context)
        {
            if (context.DocumentName != PublicApiEndpoints.DocumentName) return;

            document.Servers = [new OpenApiServer { Url = "/" }];
            document.AddComponent<IOpenApiSecurityScheme>(SecuritySchemeName, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Header,
                Name = ApiKeyAuthenticationHandler.HeaderName,
                Description = "An API key from Admin → External Connections → API Keys."
            });
            document.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(SecuritySchemeName, document)] = [] }];
        }
    }

    public sealed class MediaTypeQuery
    {
        public const string Name = "type";

        public static readonly MediaTypeQuery Marker = new();

        private MediaTypeQuery()
        {
        }
    }

    public sealed class MediaTypeQueryFilter : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            if (operation.Parameters == null || !context.ApiDescription.ActionDescriptor.EndpointMetadata.OfType<MediaTypeQuery>().Any()) return;

            for (var i = 0; i < operation.Parameters.Count; i++)
            {
                var parameter = operation.Parameters[i];
                if (parameter.In != ParameterLocation.Query || parameter.Name != MediaTypeQuery.Name) continue;

                operation.Parameters[i] = new OpenApiParameter
                {
                    Name = MediaTypeQuery.Name,
                    In = ParameterLocation.Query,
                    Required = false,
                    Description = "One kind of title. Any case, and other names are read too: " + ApiMediaTypes.Accepted + ".",
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Enum = ApiMediaTypes.Canonical.Select(name => JsonValue.Create(name)).OfType<JsonNode>().ToList()
                    }
                };
            }
        }
    }
}
