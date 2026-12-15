using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Quefy.Application.Abstractions;
using Quefy.Application.Ai;
using Quefy.Application.Common;
using Quefy.Infrastructure.External;

namespace Quefy.Api.Tests;

public class OpenRouterLanguageModelTests
{
    private static readonly LlmRequest Judge = new("vibe_judge", "Judge tracks.", """{"tracks":[]}""", "vibe_judgement", AiPrompts.JudgeSchema, 200, 0.2);

    [Fact]
    public async Task Uses_json_mode_with_schema_in_prompt_when_the_model_lacks_structured_outputs()
    {
        var server = new FakeOpenRouter(["response_format", "reasoning"]);
        server.Replies.Enqueue(Reply("""{"results":[{"id":"t0","score":90,"reason":"Banger"}]}"""));
        var llm = Create(server);

        var result = await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None);

        Assert.Equal(90, Assert.Single(result!.Results).Score);
        var body = Assert.Single(server.Completions);
        Assert.Equal("json_object", body["response_format"]!["type"]!.GetValue<string>());
        Assert.True(body["provider"]!["require_parameters"]!.GetValue<bool>());
        Assert.Equal("low", body["reasoning"]!["effort"]!.GetValue<string>());
        Assert.Equal(200 + 1024, body["max_tokens"]!.GetValue<int>());
        Assert.Contains("JSON Schema", body["messages"]![0]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Turns_reasoning_off_when_effort_is_none()
    {
        var server = new FakeOpenRouter(["structured_outputs", "response_format", "reasoning"]);
        server.Replies.Enqueue(Reply("""{"results":[]}"""));
        var llm = Create(server, effort: "none");

        await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None);

        var body = Assert.Single(server.Completions);
        Assert.False(body["reasoning"]!["enabled"]!.GetValue<bool>());
        Assert.Null(body["reasoning"]!["effort"]);
        Assert.Equal(200, body["max_tokens"]!.GetValue<int>());
    }

    [Fact]
    public async Task Uses_strict_json_schema_when_supported()
    {
        var server = new FakeOpenRouter(["structured_outputs", "response_format"]);
        server.Replies.Enqueue(Reply("""{"results":[]}"""));
        var llm = Create(server);

        await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None);

        var body = Assert.Single(server.Completions);
        Assert.Equal("json_schema", body["response_format"]!["type"]!.GetValue<string>());
        Assert.True(body["response_format"]!["json_schema"]!["strict"]!.GetValue<bool>());
        Assert.Null(body["reasoning"]);
        Assert.DoesNotContain("JSON Schema", body["messages"]![0]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Repairs_an_invalid_answer_once()
    {
        var server = new FakeOpenRouter(["response_format"]);
        server.Replies.Enqueue(Reply("There are 2 good tracks."));
        server.Replies.Enqueue(Reply("""{"results":[{"id":"t0","score":"55","reason":"Borderline"}]}"""));
        var llm = Create(server);

        var result = await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None);

        Assert.Equal(55, Assert.Single(result!.Results).Score);
        Assert.Equal(2, server.Completions.Count);
        var retry = server.Completions[1]["messages"]!.AsArray();
        Assert.Equal("assistant", retry[2]!["role"]!.GetValue<string>());
        Assert.Contains("not valid", retry[3]!["content"]!.GetValue<string>());
    }

    [Fact]
    public async Task Gives_up_after_two_invalid_answers()
    {
        var server = new FakeOpenRouter(["response_format"]);
        server.Replies.Enqueue(Reply("nope"));
        server.Replies.Enqueue(Reply("still nope"));
        var llm = Create(server);

        Assert.Null(await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None));
        Assert.Equal(2, server.Completions.Count);
    }

    [Fact]
    public async Task Rate_limit_pauses_further_calls()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.Parse("2026-10-20T00:00:00Z"));
        var server = new FakeOpenRouter(["response_format"]);
        var limited = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{"error":{"message":"Rate limit exceeded: free-models-per-min"}}""") };
        limited.Headers.TryAddWithoutValidation("Retry-After", "20");
        server.Replies.Enqueue(limited);
        var llm = Create(server, clock);

        Assert.Null(await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None));
        Assert.Null(await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None));
        Assert.Single(server.Completions);

        clock.Advance(TimeSpan.FromSeconds(21));
        server.Replies.Enqueue(Reply("""{"results":[]}"""));
        Assert.NotNull(await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None));
    }

    [Fact]
    public async Task Not_configured_without_a_key()
    {
        var server = new FakeOpenRouter([]);
        var llm = Create(server, apiKey: null);

        Assert.False(llm.IsConfigured);
        Assert.Null(await llm.CompleteJsonAsync<JudgeResponse>(Judge, CancellationToken.None));
        Assert.Empty(server.Completions);
    }

    private static OpenRouterLanguageModel Create(FakeOpenRouter server, TimeProvider? clock = null, string? apiKey = "sk-or-test", string? effort = "low") =>
        new(
            new HttpClient(server) { BaseAddress = new Uri("https://openrouter.test/api/v1/") },
            Options.Create(new AiOptions { ApiKey = apiKey, Model = "test/model:free", FallbackModels = [], ReasoningEffort = effort }),
            new OpenRouterRuntime(clock ?? TimeProvider.System),
            NullLogger<OpenRouterLanguageModel>.Instance);

    private static HttpResponseMessage Reply(string content) => Json(new JsonObject
    {
        ["model"] = "test/model:free",
        ["choices"] = new JsonArray(new JsonObject { ["finish_reason"] = "stop", ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = content } }),
        ["usage"] = new JsonObject { ["prompt_tokens"] = 10, ["completion_tokens"] = 5 },
    });

    private static HttpResponseMessage Json(JsonNode body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private sealed class FakeOpenRouter(string[] supportedParameters) : HttpMessageHandler
    {
        public Queue<HttpResponseMessage> Replies { get; } = new();

        public List<JsonNode> Completions { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get && path.EndsWith("/endpoints", StringComparison.Ordinal))
            {
                return Json(new JsonObject
                {
                    ["data"] = new JsonObject
                    {
                        ["endpoints"] = new JsonArray(new JsonObject { ["supported_parameters"] = new JsonArray([.. supportedParameters.Select(p => (JsonNode)p)]) }),
                    },
                });
            }

            Assert.EndsWith("/chat/completions", path);
            Assert.Equal("Bearer sk-or-test", request.Headers.Authorization!.ToString());
            Completions.Add(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!);
            return Replies.Dequeue();
        }
    }
}
