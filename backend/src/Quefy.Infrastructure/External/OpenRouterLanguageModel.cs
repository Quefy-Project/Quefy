using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Quefy.Application.Abstractions;
using Quefy.Application.Common;

namespace Quefy.Infrastructure.External;

/// <summary>What an OpenRouter model's endpoints accept (union of <c>supported_parameters</c>).</summary>
public sealed record OpenRouterModelInfo(bool StructuredOutputs, bool ResponseFormat, bool Reasoning)
{
    public static readonly OpenRouterModelInfo Unknown = new(false, false, false);
}

/// <summary>
/// Process-wide OpenRouter state shared by the transient typed clients: model capabilities (cached) and a
/// back-off window after rate limits or account errors, so a free-tier key isn't hammered.
/// </summary>
public sealed class OpenRouterRuntime(TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, (OpenRouterModelInfo Info, DateTimeOffset Expires)> models = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock dailyLock = new();
    private long pausedUntilTicks;
    private DateOnly day;
    private int usedToday;
    private bool capReported;

    public DateTimeOffset Now => clock.GetUtcNow();

    /// <summary>
    /// Counts one completion request against today's (UTC) server-wide cap; false once it is used up.
    /// <paramref name="firstRefusal"/> is true only for the first refusal of the day (to log it once).
    /// </summary>
    public bool TryTakeDailySlot(int cap, out bool firstRefusal)
    {
        firstRefusal = false;
        if (cap <= 0)
        {
            return true;
        }

        var today = DateOnly.FromDateTime(Now.UtcDateTime);
        lock (dailyLock)
        {
            if (today != day)
            {
                day = today;
                usedToday = 0;
                capReported = false;
            }

            if (usedToday >= cap)
            {
                firstRefusal = !capReported;
                capReported = true;
                return false;
            }

            usedToday++;
            return true;
        }
    }

    public DateTimeOffset PausedUntil => new(Interlocked.Read(ref pausedUntilTicks), TimeSpan.Zero);

    public bool IsPaused => Now < PausedUntil;

    public void PauseFor(TimeSpan duration)
    {
        var until = (Now + duration).UtcTicks;
        long current;
        do
        {
            current = Interlocked.Read(ref pausedUntilTicks);
            if (current >= until)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref pausedUntilTicks, until, current) != current);
    }

    public bool TryGetModel(string model, out OpenRouterModelInfo info)
    {
        if (models.TryGetValue(model, out var entry) && entry.Expires > Now)
        {
            info = entry.Info;
            return true;
        }

        info = OpenRouterModelInfo.Unknown;
        return false;
    }

    public void SetModel(string model, OpenRouterModelInfo info, TimeSpan ttl) => models[model] = (info, Now + ttl);
}

/// <summary>
/// OpenRouter chat completions that return schema-shaped JSON from any model:
/// strict <c>json_schema</c> where the model supports <c>structured_outputs</c>, otherwise JSON mode (or plain
/// prompting) with the schema in the system prompt. Answers are extracted, normalised and validated by
/// <see cref="JsonShape"/>; an invalid answer gets one repair turn. <c>models</c> gives provider-side fallback,
/// <c>require_parameters</c> routes only to providers that honour the chosen parameters.
/// Any failure returns null so callers degrade to deterministic fallbacks.
/// </summary>
public sealed class OpenRouterLanguageModel(HttpClient http, IOptions<AiOptions> options, OpenRouterRuntime runtime, ILogger<OpenRouterLanguageModel> log) : ILanguageModel
{
    private const int MaxAttempts = 2;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.ApiKey);

    public async Task<T?> CompleteJsonAsync<T>(LlmRequest request, CancellationToken ct) where T : class
    {
        if (!IsConfigured)
        {
            return null;
        }

        var o = options.Value;
        var started = Stopwatch.GetTimestamp();
        var outcome = "error";
        using var activity = QuefyTelemetry.ActivitySource.StartActivity($"llm {request.Purpose}");
        activity?.SetTag("gen_ai.system", "openrouter");
        activity?.SetTag("gen_ai.request.model", o.Model);

        try
        {
            if (runtime.IsPaused)
            {
                outcome = "paused";
                return null;
            }

            var model = await ModelInfoAsync(o.Model, ct);
            var mode = o.OutputMode != LlmOutputMode.Auto ? o.OutputMode
                : model.StructuredOutputs ? LlmOutputMode.JsonSchema
                : model.ResponseFormat ? LlmOutputMode.JsonObject
                : LlmOutputMode.Prompt;
            activity?.SetTag("quefy.llm.output_mode", mode.ToString());

            var schema = JsonNode.Parse(request.JsonSchema)!;
            var system = mode == LlmOutputMode.JsonSchema ? request.System : request.System + SchemaInstruction(request.JsonSchema);
            var messages = new JsonArray(
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = request.User });

            for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                if (!runtime.TryTakeDailySlot(o.DailyRequestCap, out var firstRefusal))
                {
                    outcome = "daily_cap";
                    if (firstRefusal)
                    {
                        log.LogWarning("OpenRouter daily cap of {Cap} requests reached; AI features use fallbacks until 00:00 UTC", o.DailyRequestCap);
                    }

                    return null;
                }

                var body = Body(o, model, mode, request, schema, messages);
                using var message = new HttpRequestMessage(HttpMethod.Post, "chat/completions") { Content = JsonContent.Create(body) };
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", o.ApiKey);
                message.Headers.TryAddWithoutValidation("HTTP-Referer", o.AppUrl);
                message.Headers.TryAddWithoutValidation("X-Title", o.AppName);

                using var response = await http.SendAsync(message, ct);
                var text = await response.Content.ReadAsStringAsync(ct);
                if (!response.IsSuccessStatusCode)
                {
                    outcome = $"http_{(int)response.StatusCode}";
                    BackOff(response);
                    log.LogWarning("OpenRouter {Purpose} failed with {Status}: {Body}", request.Purpose, (int)response.StatusCode, Truncate(text, 400));
                    return null;
                }

                var root = JsonNode.Parse(text);
                if (root?["error"] is { } error)
                {
                    // Mid-stream provider errors arrive as 200 with an error object.
                    outcome = "provider_error";
                    log.LogWarning("OpenRouter {Purpose} provider error: {Error}", request.Purpose, Truncate(error.ToJsonString(), 400));
                    return null;
                }

                RecordUsage(root?["usage"], activity);
                activity?.SetTag("gen_ai.response.model", root?["model"]?.GetValue<string>());
                var choice = root?["choices"]?[0];
                var content = Content(choice?["message"]?["content"]);

                var errors = new List<string>();
                var extracted = JsonShape.Extract(content);
                var shaped = extracted is null ? null : JsonShape.Normalize(extracted, schema, errors);
                if (extracted is null)
                {
                    errors.Add(string.IsNullOrWhiteSpace(content)
                        ? $"the reply was empty (finish_reason {choice?["finish_reason"]?.ToJsonString() ?? "?"})"
                        : "the reply did not contain a JSON object");
                }

                if (errors.Count == 0 && shaped is not null)
                {
                    try
                    {
                        if (shaped.Deserialize<T>(Json) is { } result)
                        {
                            outcome = attempt == 1 ? "ok" : "repaired";
                            return result;
                        }

                        errors.Add("the JSON did not match the schema");
                    }
                    catch (JsonException ex)
                    {
                        errors.Add($"the JSON did not match the schema ({ex.Message})");
                    }
                }

                outcome = string.IsNullOrWhiteSpace(content) ? "empty" : "invalid";
                log.LogInformation("OpenRouter {Purpose} attempt {Attempt} returned unusable output: {Errors}", request.Purpose, attempt, string.Join("; ", errors.Take(5)));
                if (string.IsNullOrWhiteSpace(content))
                {
                    continue; // nothing to repair: just ask again
                }

                messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = Truncate(content, 4000) });
                messages.Add(new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = $"That reply is not valid: {string.Join("; ", errors.Take(5))}. Reply again with only the corrected JSON object, nothing else.",
                });
            }

            return null;
        }
        catch (JsonException ex)
        {
            outcome = "invalid";
            log.LogWarning(ex, "OpenRouter {Purpose} returned invalid JSON", request.Purpose);
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or Polly.ExecutionRejectedException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // ExecutionRejectedException: the resilience pipeline's timeout or open circuit.
            outcome = ex is TaskCanceledException or TimeoutException or Polly.Timeout.TimeoutRejectedException ? "timeout" : "unavailable";
            log.LogWarning(ex, "OpenRouter {Purpose} unavailable", request.Purpose);
            return null;
        }
        finally
        {
            QuefyTelemetry.AiRequests.Add(1,
                new KeyValuePair<string, object?>("purpose", request.Purpose),
                new KeyValuePair<string, object?>("outcome", outcome));
            QuefyTelemetry.AiLatency.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                new KeyValuePair<string, object?>("purpose", request.Purpose));
            activity?.SetTag("quefy.outcome", outcome);
        }
    }

    /// <summary>Model capabilities from <c>GET models/{id}/endpoints</c>, cached for hours (minutes on failure).</summary>
    private async Task<OpenRouterModelInfo> ModelInfoAsync(string model, CancellationToken ct)
    {
        if (runtime.TryGetModel(model, out var cached))
        {
            return cached;
        }

        try
        {
            using var response = await http.GetAsync($"models/{model}/endpoints", ct);
            if (response.IsSuccessStatusCode)
            {
                var root = await response.Content.ReadFromJsonAsync<JsonNode>(ct);
                var parameters = (root?["data"]?["endpoints"] as JsonArray ?? [])
                    .SelectMany(e => e?["supported_parameters"] as JsonArray ?? [])
                    .Select(p => p?.GetValue<string>())
                    .OfType<string>()
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var info = new OpenRouterModelInfo(parameters.Contains("structured_outputs"), parameters.Contains("response_format"), parameters.Contains("reasoning"));
                runtime.SetModel(model, info, TimeSpan.FromHours(6));
                log.LogInformation("OpenRouter model {Model}: structured outputs {Structured}, JSON mode {JsonMode}, reasoning {Reasoning}",
                    model, info.StructuredOutputs, info.ResponseFormat, info.Reasoning);
                return info;
            }

            log.LogWarning("OpenRouter model lookup for {Model} returned {Status}", model, (int)response.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or Polly.ExecutionRejectedException
            || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            log.LogWarning(ex, "OpenRouter model lookup for {Model} failed", model);
        }

        runtime.SetModel(model, OpenRouterModelInfo.Unknown, TimeSpan.FromMinutes(5));
        return OpenRouterModelInfo.Unknown;
    }

    private static JsonObject Body(AiOptions o, OpenRouterModelInfo model, LlmOutputMode mode, LlmRequest request, JsonNode schema, JsonArray messages)
    {
        // "none" turns thinking off (OpenRouter's documented `enabled: false`; refused only by mandatory-reasoning models).
        var reasoningOff = string.Equals(o.ReasoningEffort, "none", StringComparison.OrdinalIgnoreCase);
        var body = new JsonObject
        {
            ["model"] = o.Model,
            ["messages"] = messages.DeepClone(),
            ["max_tokens"] = request.MaxTokens + (model.Reasoning && !reasoningOff ? o.ReasoningTokenHeadroom : 0),
            ["temperature"] = request.Temperature,
        };

        var fallbacks = o.FallbackModels.Where(m => !string.Equals(m, o.Model, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
        if (fallbacks.Length > 0)
        {
            body["models"] = new JsonArray([.. new[] { o.Model }.Concat(fallbacks).Select(m => (JsonNode)m)]);
        }

        switch (mode)
        {
            case LlmOutputMode.JsonSchema:
                body["response_format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject { ["name"] = request.SchemaName, ["strict"] = true, ["schema"] = schema.DeepClone() },
                };
                body["provider"] = new JsonObject { ["require_parameters"] = true };
                break;
            case LlmOutputMode.JsonObject:
                body["response_format"] = new JsonObject { ["type"] = "json_object" };
                body["provider"] = new JsonObject { ["require_parameters"] = true };
                break;
        }

        if (model.Reasoning && reasoningOff)
        {
            body["reasoning"] = new JsonObject { ["enabled"] = false };
        }
        else if (model.Reasoning && !string.IsNullOrWhiteSpace(o.ReasoningEffort))
        {
            body["reasoning"] = new JsonObject { ["effort"] = o.ReasoningEffort, ["exclude"] = true };
        }

        return body;
    }

    private static string SchemaInstruction(string jsonSchema) =>
        "\n\nOutput format: reply with one JSON object only (no prose, no Markdown fences) that validates against this JSON Schema. "
        + "Include every required property; use null where the schema allows it and nothing applies.\n"
        + JsonNode.Parse(jsonSchema)!.ToJsonString();

    /// <summary>Respects 429 Retry-After / X-RateLimit-Reset; account errors (401/402/403) pause AI for a few minutes.</summary>
    private void BackOff(HttpResponseMessage response)
    {
        TimeSpan? pause = response.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => RetryAfter(response) ?? TimeSpan.FromSeconds(30),
            HttpStatusCode.Unauthorized or HttpStatusCode.PaymentRequired or HttpStatusCode.Forbidden => TimeSpan.FromMinutes(5),
            _ => null,
        };

        if (pause is { } duration)
        {
            duration = TimeSpan.FromSeconds(Math.Clamp(duration.TotalSeconds, 5, 3600));
            runtime.PauseFor(duration);
            log.LogWarning("OpenRouter paused for {Seconds:F0} s after HTTP {Status}", duration.TotalSeconds, (int)response.StatusCode);
        }
    }

    private TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter is { } retry)
        {
            return retry.Delta ?? (retry.Date is { } date ? date - runtime.Now : null);
        }

        // OpenRouter's free-tier limits send the reset as epoch milliseconds.
        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var resetMs))
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(resetMs) - runtime.Now;
        }

        return null;
    }

    private static string? Content(JsonNode? content) => content switch
    {
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonArray parts => string.Concat(parts.Select(p => p?["text"]?.GetValue<string>())),
        _ => null,
    };

    private static void RecordUsage(JsonNode? usage, Activity? activity)
    {
        if (usage is null)
        {
            return;
        }

        var prompt = usage["prompt_tokens"]?.GetValue<int>() ?? 0;
        var completion = usage["completion_tokens"]?.GetValue<int>() ?? 0;
        QuefyTelemetry.AiTokens.Add(prompt, new KeyValuePair<string, object?>("kind", "input"));
        QuefyTelemetry.AiTokens.Add(completion, new KeyValuePair<string, object?>("kind", "output"));
        activity?.SetTag("gen_ai.usage.input_tokens", prompt);
        activity?.SetTag("gen_ai.usage.output_tokens", completion);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
