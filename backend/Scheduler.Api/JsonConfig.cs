using System.Text.Json;
using System.Text.Json.Serialization;

namespace Scheduler.Api;

public static class JsonConfig
{
    /// <summary>Shared by the HTTP API, the OpenAPI document and the MCP tool results.</summary>
    public static JsonSerializerOptions Options { get; } = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        // Web defaults accept "42" for numbers, which leaks into the OpenAPI document as integer|string.
        options.NumberHandling = JsonNumberHandling.Strict;
        // Reject bodies that omit required properties or null out non-nullable ones.
        options.RespectNullableAnnotations = true;
        options.RespectRequiredConstructorParameters = true;
        // The "type" discriminator of a command does not have to be the first property.
        options.AllowOutOfOrderMetadataProperties = true;
        return options;
    }
}
