using System.Text.Json;
using System.Text.Json.Nodes;

namespace AvaAvaDance.Desktop;

internal static class McpArguments
{
    internal static JsonObject Read(JsonElement value, JsonElement schema) =>
        (JsonObject)ReadValue(value, schema, schema, "arguments")!;

    static JsonNode? ReadValue(JsonElement value, JsonElement schema, JsonElement root, string path)
    {
        if (schema.TryGetProperty("$ref", out var reference))
            schema = root.GetProperty("$defs").GetProperty(reference.GetString()!.Split('/')[^1]);

        if (schema.TryGetProperty("anyOf", out var alternatives))
        {
            foreach (var option in alternatives.EnumerateArray())
            {
                try { return ReadValue(value, option, root, path); }
                catch (ArgumentException) { }
            }
            throw Invalid(path, "does not match the allowed types.");
        }

        if (schema.TryGetProperty("enum", out var choices) &&
            !choices.EnumerateArray().Any(choice => JsonElement.DeepEquals(value, choice)))
            throw Invalid(path, $"must be one of {choices.GetRawText()}.");
        if (schema.TryGetProperty("const", out var constant) && !JsonElement.DeepEquals(value, constant))
            throw Invalid(path, $"must be {constant.GetRawText()}.");

        return schema.GetProperty("type").GetString() switch
        {
            "object" when value.ValueKind == JsonValueKind.Object => ReadObject(value, schema, root, path),
            "array" when value.ValueKind == JsonValueKind.Array => ReadArray(value, schema, root, path),
            "integer" when value.ValueKind == JsonValueKind.Number => ReadNumber(value, schema, path, integer: true),
            "number" when value.ValueKind == JsonValueKind.Number => ReadNumber(value, schema, path, integer: false),
            "string" when value.ValueKind == JsonValueKind.String => JsonValue.Create(value.GetString()),
            "boolean" when value.ValueKind is JsonValueKind.True or JsonValueKind.False => JsonValue.Create(value.GetBoolean()),
            "null" when value.ValueKind == JsonValueKind.Null => null,
            _ => throw Invalid(path, $"must be a JSON {schema.GetProperty("type").GetString()}.")
        };
    }

    static JsonObject ReadObject(JsonElement value, JsonElement schema, JsonElement root, string path)
    {
        if (!schema.TryGetProperty("properties", out var properties))
            return JsonNode.Parse(value.GetRawText())!.AsObject();

        if (schema.TryGetProperty("required", out var required))
            foreach (var item in required.EnumerateArray())
                if (!value.TryGetProperty(item.GetString()!, out _))
                    throw Invalid(path + "." + item.GetString(), "is required.");

        if (schema.TryGetProperty("additionalProperties", out var extra) && extra.ValueKind == JsonValueKind.False)
            foreach (var property in value.EnumerateObject())
                if (!properties.TryGetProperty(property.Name, out _))
                    throw Invalid(path + "." + property.Name, "is not recognized.");

        var result = new JsonObject();
        foreach (var property in properties.EnumerateObject())
        {
            if (value.TryGetProperty(property.Name, out var supplied))
                result[property.Name] = ReadValue(supplied, property.Value, root, path + "." + property.Name);
            else if (path == "arguments" && property.Value.TryGetProperty("default", out var fallback))
                result[property.Name] = JsonNode.Parse(fallback.GetRawText());
        }
        return result;
    }

    static JsonArray ReadArray(JsonElement value, JsonElement schema, JsonElement root, string path)
    {
        CheckBounds(value.GetArrayLength(), schema, path, "minItems", "maxItems");
        var result = new JsonArray();
        foreach (var item in value.EnumerateArray())
        {
            int index = result.Count;
            var itemSchema = schema.TryGetProperty("prefixItems", out var tuple) ? tuple[index] : schema.GetProperty("items");
            result.Add(ReadValue(item, itemSchema, root, $"{path}[{index}]"));
        }
        return result;
    }

    static JsonValue ReadNumber(JsonElement value, JsonElement schema, string path, bool integer)
    {
        double number = value.GetDouble();
        if (!double.IsFinite(number))
            throw Invalid(path, "must be finite.");

        CheckBounds(number, schema, path, "minimum", "maximum");
        if (schema.TryGetProperty("exclusiveMinimum", out var threshold) && number <= threshold.GetDouble())
            throw Invalid(path, $"must be greater than {threshold.GetRawText()}.");
        if (!integer)
            return JsonValue.Create(number);
        if (value.TryGetInt64(out long exact))
            return JsonValue.Create(JsonSerializer.SerializeToElement(exact))!;
        if (value.TryGetDecimal(out decimal integral) && integral == decimal.Truncate(integral) &&
            integral >= long.MinValue && integral <= long.MaxValue)
            return JsonValue.Create(JsonSerializer.SerializeToElement((long)integral))!;
        throw Invalid(path, "must be a 64-bit integer.");
    }

    static void CheckBounds(double value, JsonElement schema, string path, string lower, string upper)
    {
        if (schema.TryGetProperty(lower, out var minimum) && value < minimum.GetDouble())
            throw Invalid(path, $"must satisfy {lower} = {minimum.GetRawText()}.");
        if (schema.TryGetProperty(upper, out var maximum) && value > maximum.GetDouble())
            throw Invalid(path, $"must satisfy {upper} = {maximum.GetRawText()}.");
    }

    static ArgumentException Invalid(string path, string message) => new($"{path} {message}");
}
