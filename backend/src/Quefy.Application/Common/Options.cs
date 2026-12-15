namespace Quefy.Application.Common;

public sealed class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>HMAC-SHA256 key, at least 32 bytes. Set via user-secrets / environment.</summary>
    public string SigningKey { get; set; } = "";

    public string Issuer { get; set; } = "quefy";

    public string Audience { get; set; } = "quefy";

    public int AccessTokenMinutes { get; set; } = 30;

    public int RefreshTokenDays { get; set; } = 90;

    public int SpeakerTokenHours { get; set; } = 24;
}

public sealed class AppOptions
{
    public const string Section = "App";

    /// <summary>Public origin used in invite links and QR codes (e.g. the tunnel URL). Falls back to the request host.</summary>
    public string? PublicBaseUrl { get; set; }

    /// <summary>Extra CORS origins allowed to call the API (the Expo web dev server, …).</summary>
    public string[] CorsOrigins { get; set; } = [];

    /// <summary>
    /// Reverse proxies (IP addresses or CIDR ranges) whose X-Forwarded-* headers are trusted, on top of loopback.
    /// Only list addresses that nobody else can connect from: a trusted peer can set any client IP.
    /// </summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>
    /// When set, /metrics answers only on this local port (keep it unpublished, e.g. the container's 9464);
    /// otherwise it shares the main port, which is fine on a dev machine.
    /// </summary>
    public int? MetricsPort { get; set; }
}

public sealed class AiOptions
{
    public const string Section = "OpenRouter";

    public string? ApiKey { get; set; }

    public string BaseUrl { get; set; } = "https://openrouter.ai/api/v1/";

    /// <summary>Primary model; OpenRouter falls back through <see cref="FallbackModels"/> on provider errors.</summary>
    public string Model { get; set; } = "nvidia/nemotron-3.5-super-vl:free";

    /// <summary>Should support at least the primary model's output mode (they are filtered by <c>require_parameters</c>).</summary>
    public string[] FallbackModels { get; set; } = ["particle-ai/particle-1:free"];

    /// <summary>
    /// How the JSON shape is enforced. <see cref="LlmOutputMode.Auto"/> reads the primary model's supported
    /// parameters from OpenRouter: strict <c>json_schema</c> when it has <c>structured_outputs</c>, otherwise
    /// JSON mode with the schema in the prompt (then validated and repaired once).
    /// </summary>
    public LlmOutputMode OutputMode { get; set; } = LlmOutputMode.Auto;

    /// <summary>
    /// Reasoning effort for models that support it; null = provider default. <c>none</c> turns thinking off: the free
    /// Nemotron burns ~900 hidden tokens even at <c>low</c> (and overran the headroom), while these short ranking tasks
    /// answer as well without it, in ~3 s instead of ~9 s. A mandatory-reasoning model rejects <c>none</c>: use <c>low</c>.
    /// </summary>
    public string? ReasoningEffort { get; set; } = "none";

    /// <summary>Extra completion tokens for reasoning models, so thinking doesn't eat the answer's budget.</summary>
    public int ReasoningTokenHeadroom { get; set; } = 1024;

    public int TimeoutSeconds { get; set; } = 25;

    /// <summary>
    /// LLM requests allowed per UTC day for the whole server (0 = no cap). Keep it under the account's free daily
    /// limit, so one busy party can't use the shared quota up; past the cap every AI feature uses its fallback.
    /// </summary>
    public int DailyRequestCap { get; set; } = 800;

    /// <summary>Sent as HTTP-Referer / X-Title for OpenRouter attribution.</summary>
    public string AppUrl { get; set; } = "https://github.com/Quefy-Project/Quefy";

    public string AppName { get; set; } = "Quefy";
}

public enum LlmOutputMode
{
    Auto,

    /// <summary>Strict <c>response_format: json_schema</c> (needs <c>structured_outputs</c>).</summary>
    JsonSchema,

    /// <summary><c>response_format: json_object</c> + the schema in the system prompt.</summary>
    JsonObject,

    /// <summary>No <c>response_format</c>; the schema in the system prompt only.</summary>
    Prompt,
}

public sealed class PlaybackOptions
{
    public const string Section = "Playback";

    /// <summary>Hand the next track to a queue-capable speaker this many seconds before the end (gapless).</summary>
    public int PrimeSecondsBeforeEnd { get; set; } = 12;

    /// <summary>A primed track may still be swapped until this many seconds before the end.</summary>
    public int SwapCutoffSeconds { get; set; } = 5;

    /// <summary>Members seen within this window count as active listeners for Fair Skip.</summary>
    public int PresenceWindowMinutes { get; set; } = 10;

    public int TickMilliseconds { get; set; } = 1000;

    /// <summary>The AI DJ fills the queue when the current track has less than this left.</summary>
    public int AutofillLeadSeconds { get; set; } = 60;

    public int AutofillCooldownSeconds { get; set; } = 120;

    /// <summary>Rooms with no activity for this long are ended automatically.</summary>
    public int RoomIdleHours { get; set; } = 12;
}
