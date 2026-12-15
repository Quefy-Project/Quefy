using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Quefy.Infrastructure.External;

/// <summary>
/// Extracts an LLM's JSON answer and normalises it against the subset of JSON Schema Quefy uses
/// (<c>type</c>, <c>properties</c>, <c>required</c>, <c>items</c>, <c>additionalProperties</c>).
/// Models without strict structured output wrap JSON in prose or fences, quote numbers, return 72.0 for an
/// integer or omit nullable fields: those are repaired here. Anything that can't be repaired is reported in
/// <c>errors</c> so the caller can ask the model once more.
/// </summary>
public static partial class JsonShape
{
    /// <summary>The first JSON object in <paramref name="content"/>, or null.</summary>
    public static JsonObject? Extract(string? content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return null;
        }

        var text = ThinkBlock().Replace(content, "").Trim();
        if (TryParseObject(text) is { } whole)
        {
            return whole;
        }

        var fence = Fence().Match(text);
        if (fence.Success && TryParseObject(fence.Groups["body"].Value) is { } fenced)
        {
            return fenced;
        }

        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? TryParseObject(text[start..(end + 1)]) : null;
    }

    /// <summary>A copy of <paramref name="value"/> shaped like <paramref name="schema"/>; problems go to <paramref name="errors"/>.</summary>
    public static JsonNode? Normalize(JsonNode? value, JsonNode schema, List<string> errors, string path = "$")
    {
        var types = Types(schema);
        bool Allows(string type) => types.Count == 0 || types.Contains(type);

        if (value is null || (value.GetValueKind() == JsonValueKind.String && Allows("null") && IsNullWord(value.GetValue<string>())))
        {
            if (Allows("null"))
            {
                return null;
            }

            if (types.Contains("array"))
            {
                return new JsonArray(); // a missing list is an empty one
            }

            errors.Add($"{path} is required");
            return null;
        }

        switch (value.GetValueKind())
        {
            case JsonValueKind.Object when Allows("object"):
                return NormalizeObject(value.AsObject(), schema, errors, path);

            case JsonValueKind.Array when Allows("array"):
                return NormalizeArray(value.AsArray(), schema, errors, path);

            case JsonValueKind.Object when types.Contains("array"):
                return NormalizeArray([value.DeepClone()], schema, errors, path); // a single item instead of a list

            case JsonValueKind.Number:
                var number = value.GetValue<double>();
                if (types.Contains("integer") && !types.Contains("number"))
                {
                    return JsonValue.Create((long)Math.Round(number, MidpointRounding.AwayFromZero));
                }

                if (Allows("number") || Allows("integer"))
                {
                    return value.DeepClone();
                }

                if (Allows("string"))
                {
                    return JsonValue.Create(number.ToString(CultureInfo.InvariantCulture));
                }

                break;

            case JsonValueKind.String:
                var text = value.GetValue<string>();
                if (Allows("string"))
                {
                    return JsonValue.Create(text);
                }

                if ((types.Contains("integer") || types.Contains("number"))
                    && double.TryParse(text.Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                {
                    return Normalize(JsonValue.Create(parsed), schema, errors, path);
                }

                if (types.Contains("boolean") && bool.TryParse(text.Trim(), out var flag))
                {
                    return JsonValue.Create(flag);
                }

                break;

            case JsonValueKind.True or JsonValueKind.False:
                if (Allows("boolean"))
                {
                    return value.DeepClone();
                }

                if (Allows("string"))
                {
                    return JsonValue.Create(value.GetValue<bool>() ? "true" : "false");
                }

                break;
        }

        errors.Add($"{path} must be {string.Join(" or ", types)}");
        return null;
    }

    private static JsonObject NormalizeObject(JsonObject value, JsonNode schema, List<string> errors, string path)
    {
        var result = new JsonObject();
        var required = (schema["required"] as JsonArray)?.Select(r => r?.GetValue<string>()).OfType<string>().ToHashSet() ?? [];
        if (schema["properties"] is not JsonObject properties)
        {
            return (JsonObject)value.DeepClone();
        }

        foreach (var (name, propertySchema) in properties)
        {
            if (propertySchema is null)
            {
                continue;
            }

            // Models drift on casing ("Score", "include_genres"): match loosely.
            var match = value.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.Ordinal)).Key
                ?? value.FirstOrDefault(p => Loose(p.Key) == Loose(name)).Key;
            if (match is null && !required.Contains(name))
            {
                continue;
            }

            result[name] = Normalize(match is null ? null : value[match], propertySchema, errors, $"{path}.{name}");
        }

        // additionalProperties: false → unknown keys are dropped, not errors.
        if (schema["additionalProperties"] is not JsonValue additional || additional.GetValueKind() != JsonValueKind.False)
        {
            foreach (var (key, node) in value)
            {
                if (!result.ContainsKey(key) && !properties.Any(p => Loose(p.Key) == Loose(key)))
                {
                    result[key] = node?.DeepClone();
                }
            }
        }

        return result;
    }

    private static JsonArray NormalizeArray(JsonArray value, JsonNode schema, List<string> errors, string path)
    {
        var result = new JsonArray();
        var items = schema["items"];
        for (var i = 0; i < value.Count; i++)
        {
            result.Add(items is null ? value[i]?.DeepClone() : Normalize(value[i], items, errors, $"{path}[{i}]"));
        }

        return result;
    }

    private static HashSet<string> Types(JsonNode schema) => schema["type"] switch
    {
        JsonValue single => [single.GetValue<string>()],
        JsonArray many => many.Select(t => t?.GetValue<string>()).OfType<string>().ToHashSet(),
        _ => [],
    };

    private static JsonObject? TryParseObject(string text)
    {
        try
        {
            return JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsNullWord(string text) => text.Trim() is "" or "null" or "none" or "n/a" or "N/A";

    private static string Loose(string name) => name.Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();

    [GeneratedRegex(@"<think>.*?</think>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlock();

    [GeneratedRegex(@"```(?:json)?\s*(?<body>.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Fence();
}
