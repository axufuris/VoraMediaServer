using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using Vora.Application.Integrations;

namespace Vora.Api.Endpoints;

public static class PublicApiDetails
{
    public const string ScopeExtension = "x-vora-scope";

    private const string Json = "application/json";

    public static string? ScopeOf(IEnumerable<object> metadata) => metadata
        .OfType<IAuthorizeData>()
        .Select(data => ApiScopes.All.FirstOrDefault(scope => PublicApiPolicies.For(scope.Id) == data.Policy)?.Id)
        .LastOrDefault(scope => scope != null);

    public sealed class PropertyFilter : ISchemaFilter
    {
        public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
        {
            if (schema is not OpenApiSchema { Properties: { } properties }) return;

            foreach (var property in context.Type.GetProperties())
            {
                var description = property.GetCustomAttribute<DescriptionAttribute>()?.Description;
                if (description == null) continue;

                var name = properties.Keys.FirstOrDefault(key => string.Equals(key, property.Name, StringComparison.OrdinalIgnoreCase));
                if (name != null && properties[name] is OpenApiSchema { Description: null } described) described.Description = description;
            }
        }
    }

    public sealed class OperationFilter(IOptions<JsonOptions> json) : IOperationFilter
    {
        public void Apply(OpenApiOperation operation, OperationFilterContext context)
        {
            if (!PublicApiDescription.IsPublic(context.ApiDescription)) return;

            var scope = ScopeOf(context.ApiDescription.ActionDescriptor.EndpointMetadata);
            if (scope != null)
            {
                operation.Extensions ??= new Dictionary<string, IOpenApiExtension>();
                operation.Extensions[ScopeExtension] = new JsonNodeExtension(JsonValue.Create(scope));
            }

            var details = PublicApiExamples.For(operation.OperationId);
            DescribeParameters(operation, context.ApiDescription, details);
            ShowExample(operation.RequestBody?.Content, details.Request);
            DescribeResponses(operation, scope, details);
        }

        private JsonNode? Node(object value) => JsonSerializer.SerializeToNode(value, json.Value.SerializerOptions);

        private void ShowExample(IDictionary<string, OpenApiMediaType>? content, object? example)
        {
            if (example != null && content != null && content.TryGetValue(Json, out var body)) body.Example = Node(example);
        }

        private void DescribeParameters(OpenApiOperation operation, ApiDescription api, PublicApiExample details)
        {
            foreach (var parameter in (operation.Parameters ?? []).OfType<OpenApiParameter>())
            {
                var source = api.ParameterDescriptions.FirstOrDefault(p => string.Equals(p.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));
                parameter.Description ??= source?.ParameterInfo()?.GetCustomAttribute<DescriptionAttribute>()?.Description;
                if (parameter.Name != null && details.Parameters.TryGetValue(parameter.Name, out var example)) parameter.Example = Node(example);
            }
        }

        private void DescribeResponses(OpenApiOperation operation, string? scope, PublicApiExample details)
        {
            var responses = operation.Responses ??= [];
            Refuse(responses, StatusCodes.Status401Unauthorized, "No key was sent, or the key is unknown, paused, expired or not allowed from this address.");
            if (scope != null) Refuse(responses, StatusCodes.Status403Forbidden, $"The key does not have the {scope} permission.");
            Refuse(responses, StatusCodes.Status429TooManyRequests, "Too many calls in a short time. Wait a minute and try again.");

            var mainAnswer = responses.Keys.Where(code => code.StartsWith('2')).Max();
            foreach (var (code, response) in responses)
            {
                if (response is not OpenApiResponse answer) continue;
                if (details.Responses.TryGetValue(int.Parse(code, CultureInfo.InvariantCulture), out var description)) answer.Description = description;

                if (code.StartsWith('2'))
                {
                    if (code == mainAnswer) ShowExample(answer.Content, details.Response);
                }
                else if (answer.Content is not { Count: > 0 })
                {
                    answer.Content = new Dictionary<string, OpenApiMediaType> { [Json] = new() { Schema = ErrorSchema() } };
                }
            }
        }

        private static void Refuse(OpenApiResponses responses, int code, string description) =>
            responses.TryAdd(code.ToString(CultureInfo.InvariantCulture), new OpenApiResponse { Description = description });

        private static OpenApiSchema ErrorSchema() => new()
        {
            Type = JsonSchemaType.Object,
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                [PublicApiProblems.ErrorField] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "What went wrong, in a sentence." }
            }
        };
    }
}
