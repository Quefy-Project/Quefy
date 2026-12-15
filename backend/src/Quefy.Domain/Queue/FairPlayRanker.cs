namespace Quefy.Domain.Queue;

/// <summary>What the ranker needs to know about one waiting track.</summary>
public sealed record RankCandidate(
    Guid ItemId,
    Guid OwnerId,
    QueueItemSource Source,
    DateTimeOffset AddedAt,
    DateTimeOffset? PinnedAt,
    int NetVotes,
    VibeVerdict Verdict,
    int? VibeScore);

/// <summary>Who requested one of the recently played tracks.</summary>
public sealed record RecentPlay(Guid OwnerId, QueueItemSource Source);

/// <summary>
/// One term of the score, kept so the client can explain "why is my song 5th?".
/// <see cref="Detail"/> carries the raw input (votes, minutes, ordinal, share %, vibe score).
/// </summary>
public sealed record RankFactor(string Kind, double Value, double? Detail = null);

public sealed record RankedItem(Guid ItemId, int Position, double Score, IReadOnlyList<RankFactor> Factors);

public sealed record FairPlayWeights(
    double Vote = 1.0,
    double Age = 1.2,
    double Ordinal = 2.0,
    double Airtime = 6.0,
    double OffVibe = 1.5,
    int AirtimeWindow = 10)
{
    public static readonly FairPlayWeights Default = new();
}

/// <summary>
/// AI Fair-Play: a deterministic, explainable ordering that balances popularity (votes), patience
/// (waiting time) and fairness (round-robin between requesters and recent airtime share).
/// <code>
/// score = Vote·net + Age·ln(1 + waitMin) − Ordinal·(k − 1) − Airtime·max(0, share − 1/C) − OffVibe·(1 − vibe/100)
/// order = pinned (by pin time) → humans (score desc) → AI DJ (score desc); ties by added time, then id
/// </code>
/// </summary>
public static class FairPlayRanker
{
    public static class Kinds
    {
        public const string Votes = "votes";
        public const string Waiting = "waiting";
        public const string OwnerOrdinal = "ownerOrdinal";
        public const string Airtime = "airtime";
        public const string OffVibe = "offVibe";
        public const string Pinned = "pinned";
        public const string AiDj = "aiDj";
    }

    public static IReadOnlyList<RankedItem> Rank(
        IReadOnlyCollection<RankCandidate> pending,
        IReadOnlyList<RecentPlay> recentPlays,
        bool applyVibePenalty,
        DateTimeOffset now,
        FairPlayWeights? weights = null)
    {
        var w = weights ?? FairPlayWeights.Default;
        if (pending.Count == 0)
        {
            return [];
        }

        // k: position of each item among its owner's own waiting tracks (1 = oldest).
        var ordinals = pending
            .GroupBy(c => c.OwnerId)
            .SelectMany(g => g.OrderBy(c => c.AddedAt).ThenBy(c => c.ItemId).Select((c, i) => (c.ItemId, Ordinal: i + 1)))
            .ToDictionary(x => x.ItemId, x => x.Ordinal);

        // Airtime share among recent human plays vs. a fair 1/C split.
        var recentHumans = recentPlays.Where(p => p.Source != QueueItemSource.AiDj).Take(w.AirtimeWindow).ToList();
        var contributors = pending.Where(c => c.Source != QueueItemSource.AiDj).Select(c => c.OwnerId)
            .Concat(recentHumans.Select(p => p.OwnerId))
            .Distinct()
            .Count();
        var fairShare = contributors == 0 ? 1.0 : 1.0 / contributors;
        var shareByOwner = recentHumans.Count == 0
            ? new Dictionary<Guid, double>()
            : recentHumans.GroupBy(p => p.OwnerId).ToDictionary(g => g.Key, g => (double)g.Count() / recentHumans.Count);

        var scored = pending.Select(c =>
        {
            var factors = new List<RankFactor>(6);
            double score = 0;

            if (c.NetVotes != 0)
            {
                var v = w.Vote * c.NetVotes;
                score += v;
                factors.Add(new RankFactor(Kinds.Votes, Round(v), c.NetVotes));
            }

            var waitMinutes = Math.Max(0, (now - c.AddedAt).TotalMinutes);
            var age = w.Age * Math.Log(1 + waitMinutes);
            score += age;
            factors.Add(new RankFactor(Kinds.Waiting, Round(age), Math.Round(waitMinutes, 1)));

            var k = ordinals[c.ItemId];
            if (k > 1)
            {
                var o = -w.Ordinal * (k - 1);
                score += o;
                factors.Add(new RankFactor(Kinds.OwnerOrdinal, Round(o), k));
            }

            if (c.Source != QueueItemSource.AiDj && shareByOwner.TryGetValue(c.OwnerId, out var share) && share > fairShare)
            {
                var a = -w.Airtime * (share - fairShare);
                score += a;
                factors.Add(new RankFactor(Kinds.Airtime, Round(a), Math.Round(share * 100)));
            }

            if (applyVibePenalty && c.Verdict is VibeVerdict.Off or VibeVerdict.Borderline && c.VibeScore is { } vibe)
            {
                var p = -w.OffVibe * (1 - (vibe / 100.0));
                score += p;
                factors.Add(new RankFactor(Kinds.OffVibe, Round(p), vibe));
            }

            if (c.PinnedAt is not null)
            {
                factors.Insert(0, new RankFactor(Kinds.Pinned, 0));
            }

            if (c.Source == QueueItemSource.AiDj)
            {
                factors.Insert(0, new RankFactor(Kinds.AiDj, 0));
            }

            return (Candidate: c, Score: Round(score), Factors: (IReadOnlyList<RankFactor>)factors);
        });

        return scored
            .OrderBy(s => s.Candidate.PinnedAt is null ? 1 : 0)
            .ThenBy(s => s.Candidate.PinnedAt ?? DateTimeOffset.MaxValue)
            .ThenBy(s => s.Candidate.Source == QueueItemSource.AiDj ? 1 : 0)
            .ThenByDescending(s => s.Score)
            .ThenBy(s => s.Candidate.AddedAt)
            .ThenBy(s => s.Candidate.ItemId)
            .Select((s, i) => new RankedItem(s.Candidate.ItemId, i + 1, s.Score, s.Factors))
            .ToList();
    }

    private static double Round(double value) => Math.Round(value, 2);
}
