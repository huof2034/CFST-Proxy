#nullable enable

namespace ServiceLib.Cfst;

internal static class CfRanking
{
    internal const int SampleBytes = 4 * 1024 * 1024;

    public static CfRunSnapshot Complete(CfRunSnapshot run)
    {
        var lines = run.Lines.Select(Measure).ToArray();
        var eligible = lines.Where(line => line.ThroughputBytesPerSecond.HasValue).ToArray();
        var fastestBodyTicks = eligible.Min(line => (decimal?)BodyTicks(line)) ?? 0;
        bool IsWithinFastestBand(CfLineSnapshot line) => BodyTicks(line) * 9 <= fastestBodyTicks * 10;
        var ordered = eligible
            .OrderByDescending(IsWithinFastestBand)
            .ThenBy(line => IsWithinFastestBand(line) ? line.AverageFirstByteTime : null)
            .ThenByDescending(line => line.ThroughputBytesPerSecond)
            .ThenBy(ReferencePriority)
            .ThenBy(line => line.Address, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var ranks = new Dictionary<CfLineSnapshot, int>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < ordered.Length; index++)
        {
            ranks[ordered[index]] = index + 1;
        }

        var recommendation = GetRecommendation(ordered);
        var canAdd = recommendation is CfRecommendationState.CandidatePreferred or CfRecommendationState.CandidatePreferredWithoutBaseline;
        return run with
        {
            Stage = CfRunStage.Completed,
            Lines = lines.Select(line => line with { Rank = ranks.TryGetValue(line, out var rank) ? rank : null }).ToArray(),
            Recommendation = recommendation,
            PreferredAddress = canAdd ? ordered[0].Address : null,
            CanAddPreferred = canAdd,
            RemainingBudget = null
        };
    }

    private static CfLineSnapshot Measure(CfLineSnapshot line)
    {
        var samples = line.Samples;
        if (samples.Count != 2 || samples[0].Round != 1 || samples[1].Round != 2 ||
            !samples.All(sample => sample.Status == CfSampleStatus.Completed && sample.ReceivedBytes == SampleBytes &&
                sample.BodyTime > TimeSpan.Zero && sample.FirstByteTime >= TimeSpan.Zero))
        {
            return line with { ThroughputBytesPerSecond = null, AverageFirstByteTime = null, Rank = null };
        }

        var bodySeconds = (double)(BodyTicks(line) / TimeSpan.TicksPerSecond);
        var averageFirstByteMilliseconds = samples.Average(sample => sample.FirstByteTime!.Value.TotalMilliseconds);
        return line with
        {
            ThroughputBytesPerSecond = SampleBytes * 2 / bodySeconds,
            AverageFirstByteTime = TimeSpan.FromMilliseconds(averageFirstByteMilliseconds),
            Rank = null
        };
    }

    private static decimal BodyTicks(CfLineSnapshot line) => line.Samples.Sum(sample => (decimal)sample.BodyTime!.Value.Ticks);

    private static int ReferencePriority(CfLineSnapshot line)
    {
        if (line.Roles.HasFlag(CfLineRole.CurrentIp))
        {
            return 0;
        }
        return line.Roles.HasFlag(CfLineRole.DomainBaseline) ? 1 : 2;
    }

    private static CfRecommendationState GetRecommendation(CfLineSnapshot[] ranked)
    {
        if (!ranked.Any(line => line.Roles.HasFlag(CfLineRole.Candidate)))
        {
            return CfRecommendationState.NoEligibleCandidate;
        }

        return ReferencePriority(ranked[0]) switch
        {
            0 => CfRecommendationState.CurrentLinePreferred,
            1 => CfRecommendationState.DomainBaselinePreferred,
            _ => ranked.Any(line => ReferencePriority(line) < 2)
                ? CfRecommendationState.CandidatePreferred
                : CfRecommendationState.CandidatePreferredWithoutBaseline
        };
    }
}
