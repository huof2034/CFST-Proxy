#nullable enable

namespace ServiceLib.Cfst;

public sealed class CfstOptimizationService : ICfOptimizationService
{
    private readonly TimeSpan _runBudget;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _profileWrites = new(1, 1);
    private Run? _run;
    private CfRunSnapshot? _snapshot;
    private Config Config => AppManager.Instance.Config;

    public CfRunSnapshot? Snapshot => Volatile.Read(ref _snapshot);
    public event Action<CfRunSnapshot>? SnapshotChanged;

    public CfstOptimizationService() : this(TimeSpan.FromMinutes(5)) { }

    internal CfstOptimizationService(TimeSpan runBudget) => _runBudget = runBudget;

    public async Task<IReadOnlyList<CfTemplateOption>> ListTemplatesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var nodes = await AppManager.Instance.ProfileItems("") ?? [];
        var options = nodes.Where(node => node.ConfigType == EConfigType.VLESS).Select(node =>
            new CfTemplateOption(node.IndexId, node.Remarks ?? node.Address ?? "-", node.Address ?? "", node.Port, false, GetTemplateIssue(node))).ToArray();
        var preferred = options.FirstOrDefault(option => option.IsAvailable && option.ProfileId == Config.IndexId) ??
            options.FirstOrDefault(option => option.IsAvailable);
        return options.Select(option => option with { IsDefault = option == preferred }).ToArray();
    }

    public async Task<CfStartResult> StartAsync(CfOptimizationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var node = await AppManager.Instance.GetProfileItem(request.TemplateProfileId);
        var issue = GetTemplateIssue(node);
        if (issue is not null)
        {
            return new(null, issue);
        }

        var source = request.DownloadSource?.Kind ?? CfDownloadSourceKind.Cloudflare;
        var download = CfstDownload.Resolve(source, request.DownloadSource?.CustomUri);
        if (download is null)
        {
            return new(null, new("CfstInvalidDownloadSource"));
        }

        var config = JsonUtils.DeepCopy(Config) ?? throw new InvalidOperationException("Unable to snapshot the proxy configuration.");
        var template = JsonUtils.DeepCopy(node!)!;
        var originalSelection = CfstHostState.ReadOriginalConfig()?.IndexId;
        var currentId = CfstDesktopRuntime.ConnectedProfileId ?? originalSelection;
        var current = string.IsNullOrEmpty(currentId) ? null : await AppManager.Instance.GetProfileItem(currentId);
        var key = GetConnectionKey(config, template);
        var comparableCurrent = current?.ConfigType == EConfigType.VLESS && IPAddress.TryParse(current.Address, out var ip) &&
            ip.AddressFamily == AddressFamily.InterNetwork && GetConnectionKey(config, current, template.Address) == key
            ? ip.ToString() : null;
        await _profileWrites.WaitAsync(cancellationToken);
        try
        {
            lock (_gate)
            {
                if (_run is { Work.IsCompleted: false })
                {
                    return new(null, new("CfstRunAlreadyActive"));
                }
                var run = new Run(template, key);
                var first = new CfRunSnapshot(run.Id, template.IndexId, CfRunStage.Queued, source,
                    0, 0, 0, TimeSpan.Zero, _runBudget, []);
                _run = run;
                Volatile.Write(ref _snapshot, first);
                run.Work = Task.Run(() => MeasureAsync(run, first, config, comparableCurrent, download));
                return new(run.Id);
            }
        }
        finally
        {
            _profileWrites.Release();
        }
    }

    public async Task CancelAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        Task? work = null;
        lock (_gate)
        {
            if (_run is { } run && run.Id == runId && !run.Finished)
            {
                run.Cancellation.Cancel();
                work = run.Work;
            }
        }
        if (work is not null)
        {
            await work.WaitAsync(cancellationToken);
        }
    }

    public Task<CfAddResult> AddPreferredAsync(Guid runId, CancellationToken cancellationToken = default)
        => AddNodeAsync(runId, null, cancellationToken);

    public Task<CfAddResult> AddCandidateAsync(Guid runId, string address, CancellationToken cancellationToken = default)
        => AddNodeAsync(runId, address ?? string.Empty, cancellationToken);

    private async Task<CfAddResult> AddNodeAsync(Guid runId, string? candidateAddress, CancellationToken cancellationToken)
    {
        await _profileWrites.WaitAsync(cancellationToken);
        try
        {
            Run? run;
            CfRunSnapshot? completed;
            lock (_gate)
            {
                run = _run;
                completed = Snapshot;
            }
            if (run is null || completed is null || completed.RunId != runId || run.Id != runId)
            {
                return new(CfAddStatus.StaleRun);
            }
            if (candidateAddress is null && (!completed.CanAddPreferred || completed.PreferredAddress is null))
            {
                return new(CfAddStatus.NoPreferred);
            }
            if (candidateAddress is not null && (completed.Stage != CfRunStage.Completed ||
                !completed.Lines.Any(line => line.CanImportCandidate && line.Address == candidateAddress)))
            {
                return new(CfAddStatus.CandidateUnavailable);
            }
            var address = candidateAddress ?? completed.PreferredAddress!;

            var savedTemplate = await AppManager.Instance.GetProfileItem(run.Template.IndexId);
            if (GetTemplateIssue(savedTemplate) is not null || savedTemplate!.Address != run.Template.Address ||
                GetConnectionKey(Config, savedTemplate) != run.Key || Snapshot?.RunId != runId)
            {
                return new(CfAddStatus.StaleRun);
            }

            var sameAddress = IPAddress.Parse(address);
            var existing = (await AppManager.Instance.ProfileItems("") ?? [])
                .Where(profile => profile.ConfigType == EConfigType.VLESS &&
                    IPAddress.TryParse(profile.Address, out var existingIp) && sameAddress.Equals(existingIp))
                .FirstOrDefault(profile => GetConnectionKey(Config, profile, run.Template.Address) == run.Key);
            if (Snapshot?.RunId != runId)
            {
                return new(CfAddStatus.StaleRun);
            }
            if (existing is not null)
            {
                return new(CfAddStatus.AlreadyExists, existing.IndexId);
            }

            var node = JsonUtils.DeepCopy(savedTemplate)!;
            node.Address = address;
            node.Remarks = $"{savedTemplate.Remarks} · CF {address}";
            node.IndexId = "";
            node.Subid = "";
            node.IsSub = false;
            if (GetConnectionKey(Config, node, run.Template.Address) != run.Key || Snapshot?.RunId != runId)
            {
                return new(CfAddStatus.StaleRun);
            }
            return await ConfigHandler.AddVlessServer(Config, node) == 0
                ? new(CfAddStatus.Added, node.IndexId)
                : new(CfAddStatus.SaveFailed, Issue: new("CfstPreferredSaveFailed"));
        }
        catch (Exception exception) when (exception is SQLiteException or IOException or InvalidOperationException)
        {
            return new(CfAddStatus.SaveFailed, Issue: new("CfstPreferredSaveFailed"));
        }
        finally
        {
            _profileWrites.Release();
        }
    }

    private async Task MeasureAsync(Run run, CfRunSnapshot snapshot, Config config, string? current, CfstDownload download)
    {
        var start = Stopwatch.GetTimestamp();
        using var budget = new CancellationTokenSource(_runBudget);
        using var tun = new CancellationTokenSource();
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(run.Cancellation.Token, budget.Token, tun.Token);
        var token = lifetime.Token;
        var monitor = MonitorTunAsync(tun, token);
        DirectoryInfo? directory = null;
        try
        {
            if (CfstHostState.IsTunActive())
            {
                tun.Cancel();
            }
            token.ThrowIfCancellationRequested();
            directory = Directory.CreateDirectory(Utils.GetTempPath("cfst-" + run.Id.ToString("N")));
            using var screeningBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
            screeningBudget.CancelAfter(TimeSpan.FromSeconds(45));
            Update(snapshot with { Stage = CfRunStage.Screening });
            IReadOnlyList<CfstCandidate> screening;
            try
            {
                screening = await CfstScreening.ScreenAsync(directory.FullName, run.Template.Port, screeningBudget.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new CfstRunException("CfstScreeningTimedOut");
            }

            Update(snapshot with { Stage = CfRunStage.VerifyingTls });
            using var tlsBudget = CancellationTokenSource.CreateLinkedTokenSource(token);
            tlsBudget.CancelAfter(TimeSpan.FromSeconds(30));
            var outbound = CoreConfigV2rayService.BuildCfstOutbound(config, run.Template, "template");
            var sni = outbound.streamSettings?.tlsSettings?.serverName ?? throw new CfstRunException("CfstTemplateNeedsExplicitHost");
            IReadOnlyList<CfstCandidate> candidates;
            try
            {
                candidates = await CfstScreening.VerifyTlsAsync(screening, run.Template.Port, sni, tlsBudget.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new CfstRunException("CfstTlsTimedOut");
            }

            var lines = BuildLines(run.Template.Address, current, candidates);
            Update(snapshot with { Stage = CfRunStage.MeasuringProxy, Lines = lines.ToArray(), PlannedSamples = lines.Count * 2 });
            await using (var xray = await CfstXraySession.OpenAsync(config, run.Template, lines, directory.FullName, token))
            {
                for (var round = 1; round <= 2; round++)
                {
                    var indices = Enumerable.Range(0, lines.Count);
                    foreach (var index in round == 1 ? indices : indices.Reverse())
                    {
                        var sample = await download.MeasureAsync(round, xray.Ports[index], token);
                        var line = lines[index];
                        lines[index] = line with { Samples = [.. line.Samples, sample] };
                        Update(snapshot with
                        {
                            Lines = lines.ToArray(),
                            CompletedSamples = snapshot.CompletedSamples + 1,
                            SuccessfulSamples = snapshot.SuccessfulSamples + (sample.Status == CfSampleStatus.Completed ? 1 : 0)
                        });
                    }
                }
            }
            token.ThrowIfCancellationRequested();
            Update(CfRanking.Complete(snapshot));
        }
        catch (OperationCanceledException)
        {
            var stage = tun.IsCancellationRequested ? CfRunStage.BlockedByTun :
                run.Cancellation.IsCancellationRequested ? CfRunStage.Canceled : CfRunStage.TimedOut;
            Update(snapshot with
            {
                Stage = stage,
                Issue = stage == CfRunStage.BlockedByTun ? new("CfstTestingBlockedByTun") : null
            });
        }
        catch (CfstRunException exception)
        {
            Update(snapshot with
            {
                Stage = exception.Message.EndsWith("TimedOut", StringComparison.Ordinal) ? CfRunStage.TimedOut : CfRunStage.Failed,
                Issue = new(exception.Message)
            });
        }
        catch (Exception exception)
        {
            Logging.SaveLog("CFST optimization failed", exception);
            Update(snapshot with { Stage = CfRunStage.Failed, Issue = new("CfstOptimizationFailed") });
        }
        finally
        {
            await lifetime.CancelAsync();
            await monitor;
            if (directory is { Exists: true } && !directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                try { directory.Delete(recursive: true); }
                catch (IOException exception) { Logging.SaveLog("CFST temporary directory cleanup", exception); }
            }
            lock (_gate)
            {
                run.Finished = true;
                run.Cancellation.Dispose();
            }
        }

        void Update(CfRunSnapshot next)
        {
            var elapsed = Stopwatch.GetElapsedTime(start);
            var active = next.Stage is CfRunStage.Queued or CfRunStage.Screening or CfRunStage.VerifyingTls or CfRunStage.MeasuringProxy;
            snapshot = next with
            {
                Elapsed = elapsed,
                LastActiveStage = active ? next.Stage : snapshot.LastActiveStage,
                RemainingBudget = active ? _runBudget - TimeSpan.FromTicks(Math.Min(elapsed.Ticks, _runBudget.Ticks)) : null
            };
            Volatile.Write(ref _snapshot, snapshot);
            SnapshotChanged?.Invoke(snapshot);
        }
    }

    internal static List<CfLineSnapshot> BuildLines(string domain, string? current, IReadOnlyList<CfstCandidate> candidates)
    {
        var lines = new List<CfLineSnapshot> { new(CfLineRole.DomainBaseline, domain, null, []) };
        var candidateLines = candidates.Select(candidate =>
        {
            var address = candidate.Address.ToString();
            var role = address == current ? CfLineRole.Candidate | CfLineRole.CurrentIp : CfLineRole.Candidate;
            return new CfLineSnapshot(role, address, candidate.Cidr, []);
        }).ToArray();
        var currentLine = candidateLines.FirstOrDefault(line => line.Roles.HasFlag(CfLineRole.CurrentIp));
        lines.AddRange(candidateLines.Take(3).Where(line => line != currentLine));
        if (current is not null)
        {
            lines.Add(currentLine ?? new(CfLineRole.CurrentIp, current, null, []));
        }
        lines.AddRange(candidateLines.Skip(3).Where(line => line != currentLine));
        return lines;
    }

    private static async Task MonitorTunAsync(CancellationTokenSource tun, CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        try
        {
            while (await timer.WaitForNextTickAsync(token))
            {
                if (CfstHostState.IsTunActive())
                {
                    await tun.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (NetworkInformationException) { }
    }

    private static CfstIssue? GetTemplateIssue(ProfileItem? node)
    {
        if (node is null || node.ConfigType != EConfigType.VLESS || node.GetNetwork() != nameof(ETransport.ws) ||
            node.StreamSecurity != Global.StreamSecurity || !node.IsValid())
        {
            return new("CfstTemplateUnavailable");
        }
        if (Uri.CheckHostName(node.Address) != UriHostNameType.Dns)
        {
            return new("CfstTemplateRequiresDomain");
        }
        var host = node.GetTransportExtra().Host;
        var sni = string.IsNullOrWhiteSpace(node.Sni) ? host?.Split(',')[0].Trim() : node.Sni.Trim();
        return string.IsNullOrWhiteSpace(host) || Uri.CheckHostName(sni) != UriHostNameType.Dns
            ? new("CfstTemplateNeedsExplicitHost")
            : null;
    }

    private static string GetConnectionKey(Config config, ProfileItem node, string? normalizedAddress = null)
    {
        var outbound = CoreConfigV2rayService.BuildCfstOutbound(config, node, "template");
        if (normalizedAddress is not null)
        {
            outbound.settings.address = normalizedAddress;
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonUtils.Serialize(outbound, indented: false))));
    }

    private sealed class Run(ProfileItem template, string key)
    {
        public Guid Id { get; } = Guid.NewGuid();
        public ProfileItem Template { get; } = template;
        public string Key { get; } = key;
        public CancellationTokenSource Cancellation { get; } = new();
        public Task Work { get; set; } = Task.CompletedTask;
        public bool Finished { get; set; }
    }
}
