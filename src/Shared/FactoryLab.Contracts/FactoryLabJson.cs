using System.Text.Json;
using System.Text.Json.Serialization;

namespace FactoryLab.Contracts;

/// <summary>JSON conventions used on the wire: camelCase and enums as strings.</summary>
public static class FactoryLabJson
{
    public static readonly JsonSerializerOptions Options = Create();

    public static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
