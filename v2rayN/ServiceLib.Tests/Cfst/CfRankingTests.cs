#nullable enable

using ServiceLib.Cfst;
using ServiceLib.Cfst.Preview;

namespace ServiceLib.Tests.Cfst;

public sealed class CfRankingTests
{
    [Test]
    public async Task ExactlyNinetyPercent_UsesFirstByteTime()
    {
        var domain = Line(CfLineRole.DomainBaseline, "example.com", TimeSpan.FromSeconds(9), 300);
        var candidate = Line(CfLineRole.Candidate, "192.0.2.25", TimeSpan.FromSeconds(10), 200);

        var completed = Rank(domain, candidate);

        await completed.PreferredAddress.Should().BeEqualTo(candidate.Address);
        await completed.Recommendation.Should().BeEqualTo(CfRecommendationState.CandidatePreferred);
    }

    [Test]
    public async Task OutsideNinetyPercent_FirstByteTimeCannotWin()
    {
        var current = Line(CfLineRole.CurrentIp, "192.0.2.10", TimeSpan.FromSeconds(9), 300);
        var candidate = Line(CfLineRole.Candidate, "192.0.2.25", TimeSpan.FromSeconds(10) + TimeSpan.FromTicks(1), 100);

        var completed = Rank(current, candidate);

        await completed.Recommendation.Should().BeEqualTo(CfRecommendationState.CurrentLinePreferred);
        await completed.CanAddPreferred.Should().BeFalse();
    }

    [Test]
    public async Task ShortSecondDownload_IsExcludedEvenWithSuccessfulStatus()
    {
        var candidate = Line(CfLineRole.Candidate, "192.0.2.25", TimeSpan.FromSeconds(1), 150);
        candidate = candidate with { Samples = [candidate.Samples[0], candidate.Samples[1] with { ReceivedBytes = 500 }] };

        var completed = Rank(candidate);

        await completed.Recommendation.Should().BeEqualTo(CfRecommendationState.NoEligibleCandidate);
        await completed.CanAddPreferred.Should().BeFalse();
        await (completed.Lines[0].Rank.HasValue).Should().BeFalse();
    }

    [Test]
    public async Task CurrentIpThatAlsoPassedScreening_IsStillTreatedAsCurrent()
    {
        var current = Line(CfLineRole.CurrentIp | CfLineRole.Candidate, "192.0.2.10", TimeSpan.FromSeconds(2), 180);
        var domain = Line(CfLineRole.DomainBaseline, "example.com", TimeSpan.FromSeconds(2), 215);

        var completed = Rank(domain, current);

        await completed.Recommendation.Should().BeEqualTo(CfRecommendationState.CurrentLinePreferred);
        await completed.CanAddPreferred.Should().BeFalse();
    }

    [Test]
    public async Task PreviewOutcomesMatchTheirRequestedStatesAndDuplicateAdds()
    {
        var service = new PreviewCfOptimizationService();
        foreach (var outcome in Enum.GetValues<CfRecommendationState>())
        {
            service.Show(CfRunStage.Completed, outcome);
            await service.Snapshot!.Recommendation.Should().BeEqualTo(outcome);
        }

        service.Show(CfRunStage.Completed);
        var runId = service.Snapshot!.RunId;
        await (await service.AddPreferredAsync(runId)).Status.Should().BeEqualTo(CfAddStatus.Added);
        await (await service.AddPreferredAsync(runId)).Status.Should().BeEqualTo(CfAddStatus.AlreadyExists);
    }

    [Test]
    public async Task CandidateCanBeImportedWhenCurrentLineWins()
    {
        var service = new PreviewCfOptimizationService();
        service.Show(CfRunStage.Completed, CfRecommendationState.CurrentLinePreferred);
        var run = service.Snapshot!;
        var candidates = run.Lines.Where(line => line.CanImportCandidate).ToArray();

        await run.CanAddPreferred.Should().BeFalse();
        await candidates.Length.Should().BeEqualTo(2);
        var selected = candidates.OrderByDescending(line => line.Rank).First();
        await (await service.AddCandidateAsync(run.RunId, selected.Address)).Status.Should().BeEqualTo(CfAddStatus.Added);
        await (await service.AddCandidateAsync(run.RunId, selected.Address)).Status.Should().BeEqualTo(CfAddStatus.AlreadyExists);
        await (await service.AddCandidateAsync(run.RunId, "example.com")).Status.Should().BeEqualTo(CfAddStatus.CandidateUnavailable);
        await (await service.AddCandidateAsync(Guid.NewGuid(), selected.Address)).Status.Should().BeEqualTo(CfAddStatus.StaleRun);

        service.Show(CfRunStage.Completed, CfRecommendationState.NoEligibleCandidate);
        await (await service.AddCandidateAsync(run.RunId, selected.Address)).Status.Should().BeEqualTo(CfAddStatus.CandidateUnavailable);
    }

    private static CfRunSnapshot Rank(params CfLineSnapshot[] lines)
        => CfRanking.Complete(new(Guid.NewGuid(), "test-template", CfRunStage.MeasuringProxy, CfDownloadSourceKind.Cloudflare,
            lines.Length * 2, lines.Length * 2, lines.Length * 2, TimeSpan.Zero, null, lines));

    private static CfLineSnapshot Line(CfLineRole role, string address, TimeSpan bodyTime, int firstByteMilliseconds)
    {
        var firstByte = TimeSpan.FromMilliseconds(firstByteMilliseconds);
        var sample = new CfSample(1, CfSampleStatus.Completed, CfRanking.SampleBytes, firstByte + bodyTime, firstByte, bodyTime);
        return new(role, address, null, [sample, sample with { Round = 2 }]);
    }
}
