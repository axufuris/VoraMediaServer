using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Vora.Api.Endpoints;

public sealed class OptionalJsonBody<T> : IEndpointParameterMetadataProvider where T : class
{
    public const string NotJsonError = "Send the body as application/json, or send no body.";
    public const string UnreadableError = "The body isn't JSON this request can read.";

    private OptionalJsonBody(T? value) => Value = value;

    public T? Value { get; }

    public static async ValueTask<OptionalJsonBody<T>> BindAsync(HttpContext context)
    {
        var request = context.Request;
        var isJson = request.HasJsonContentType();
        if (request.ContentLength == 0 || (request.ContentLength == null && !isJson)) return new(null);
        if (!isJson) throw new ArgumentException(NotJsonError);

        try
        {
            return new(await request.ReadFromJsonAsync<T>(context.RequestAborted));
        }
        catch (JsonException e)
        {
            throw new ArgumentException(UnreadableError, e);
        }
    }

    public static void PopulateMetadata(ParameterInfo parameter, EndpointBuilder builder) =>
        builder.Metadata.Add(new OptionalJsonBodyType(typeof(T)));
}

public sealed record OptionalJsonBodyType(Type BodyType);

public sealed class OptionalJsonBodyFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var body = context.ApiDescription.ActionDescriptor.EndpointMetadata.OfType<OptionalJsonBodyType>().FirstOrDefault();
        if (body == null) return;

        operation.RequestBody = new OpenApiRequestBody
        {
            Required = false,
            Content = new Dictionary<string, OpenApiMediaType>
            {
                ["application/json"] = new() { Schema = context.SchemaGenerator.GenerateSchema(body.BodyType, context.SchemaRepository) }
            }
        };
    }
}
