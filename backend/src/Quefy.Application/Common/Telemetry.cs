using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Quefy.Application.Common;

/// <summary>
/// Custom traces and metrics. Exported by OpenTelemetry (OTLP / Prometheus) in the Api; the metric
/// names are the operational and product metrics of the monitoring and analytics models.
/// </summary>
public static class QuefyTelemetry
{
    public const string Name = "Quefy";

    public static readonly ActivitySource ActivitySource = new(Name);
    public static readonly Meter Meter = new(Name, "1.0");

    public static readonly Counter<long> RoomsCreated = Meter.CreateCounter<long>("quefy.rooms.created", description: "Parties created");
    public static readonly Counter<long> MembersJoined = Meter.CreateCounter<long>("quefy.members.joined", description: "Room joins (tag: rejoin)");
    public static readonly Counter<long> TracksAdded = Meter.CreateCounter<long>("quefy.queue.tracks_added", description: "Tracks added (tag: source)");
    public static readonly Counter<long> AddRejected = Meter.CreateCounter<long>("quefy.queue.add_rejected", description: "Add attempts rejected by Fair-Play (tag: code)");
    public static readonly Counter<long> VotesCast = Meter.CreateCounter<long>("quefy.votes.cast", description: "Up/down votes (tag: value)");
    public static readonly Counter<long> SkipVotes = Meter.CreateCounter<long>("quefy.skip_votes.cast", description: "Skip votes");
    public static readonly Counter<long> TracksEnded = Meter.CreateCounter<long>("quefy.playback.tracks_ended", description: "Tracks that stopped playing (tag: reason)");
    public static readonly Counter<long> Transitions = Meter.CreateCounter<long>("quefy.playback.transitions", description: "Track changes on speakers (tag: gapless)");
    public static readonly Counter<long> SpeakerErrors = Meter.CreateCounter<long>("quefy.speaker.errors", description: "Errors reported by speakers (tag: code)");
    public static readonly Counter<long> AiRequests = Meter.CreateCounter<long>("quefy.ai.requests", description: "LLM requests (tags: purpose, outcome)");
    public static readonly Counter<long> AiTokens = Meter.CreateCounter<long>("quefy.ai.tokens", description: "LLM tokens (tag: kind)");
    public static readonly Histogram<double> AiLatency = Meter.CreateHistogram<double>("quefy.ai.duration", "ms", "LLM request latency (tag: purpose)");
    public static readonly Counter<long> VibeEvaluations = Meter.CreateCounter<long>("quefy.vibe.evaluations", description: "Vibe judgements (tags: source, verdict)");
    public static readonly Histogram<double> VibeLatency = Meter.CreateHistogram<double>("quefy.vibe.evaluation.duration", "ms", "Time from add to vibe verdict");
    public static readonly Counter<long> CatalogRequests = Meter.CreateCounter<long>("quefy.catalog.requests", description: "Upstream catalog calls (tags: provider, operation, outcome)");
    public static readonly Counter<long> SearchRequests = Meter.CreateCounter<long>("quefy.search.requests", description: "Searches served (tag: cache)");
    public static readonly Counter<long> DjTracksAdded = Meter.CreateCounter<long>("quefy.dj.tracks_added", description: "Tracks added by the AI DJ (tag: strategy)");
    public static readonly Counter<long> RateLimitRejections = Meter.CreateCounter<long>("quefy.ratelimit.rejections", description: "Requests rejected by rate limiting (tag: policy)");
    public static readonly Counter<long> PairingFailures = Meter.CreateCounter<long>("quefy.pairing.failures", description: "Wrong or expired speaker pairing codes");
    public static readonly Counter<long> RealtimeBroadcasts = Meter.CreateCounter<long>("quefy.realtime.broadcasts", description: "Realtime events sent to rooms (tag: kind)");
}
