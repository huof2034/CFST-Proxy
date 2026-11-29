#nullable enable

using ServiceLib.Cfst;

namespace v2rayN.Desktop.Common;

public static class CfstLocalizer
{
    private static readonly Dictionary<string, string> FallbackStrings = new(StringComparer.Ordinal)
    {
        ["CfstOriginalClientRunning"] = "检测到原版 v2rayN 正在运行或占用系统代理，请先退出原版代理后再建立正式连接。",
        ["CfstProfileUnavailable"] = "所选节点不可用或已被移除，请重新选择有效节点。",
        ["CfstNoProfile"] = "请先添加或选择一个节点。",
        ["CfstPortOccupied"] = "本地入站端口已被占用，请改用空闲端口。",
        ["CfstTunRequiresAdmin"] = "连接 TUN 需要管理员权限。",
        ["CfstConnectionFailed"] = "代理内核未成功连接。请查看日志或切换节点后重试。",
        ["CfstSystemProxyFailed"] = "系统代理未成功应用。请检查系统代理设置后重试。",
        ["CfstTemplateNeedsExplicitHost"] = "模板需保留明确的 WebSocket Host 及有效 TLS 域名，请在节点设置中补全。",
        ["CfstInvalidDownloadSource"] = "请提供有效的 HTTPS 下载地址。",
        ["CfstScreeningProgramMissing"] = "找不到 CFST 测速程序，请检查便携目录。",
        ["CfstScreeningFailed"] = "CFST 初筛失败。请重试或查看日志。",
        ["CfstScreeningTimedOut"] = "CFST 初筛超过 45 秒。",
        ["CfstTlsTimedOut"] = "TLS 验证超过 30 秒。",
        ["CfstRangesUnavailable"] = "无法读取 Cloudflare 官方 IPv4 网段。",
        ["CfstXrayMissing"] = "找不到 Xray 测速内核，请检查便携目录。",
        ["CfstXrayStartFailed"] = "独立 Xray 测速进程未成功启动。",
        ["CfstInvalidDownloadResponse"] = "下载源响应的状态、区间或编码与 4 MiB 测速要求不符。",
        ["CfstIncompleteDownload"] = "样本未收到完整的 4 MiB 正文。",
        ["CfstProxyDownloadFailed"] = "经测试线路的代理下载失败。",
        ["CfstPreferredSaveFailed"] = "保存优选节点失败，请查看节点列表后重试。",
        ["CfstOptimizationFailed"] = "优选测速未能完成，请查看日志后重试。",
        ["CfstTemplateRequiresDomain"] = "该节点地址不是域名，无法作为 Cloudflare 优选的域名模板。",
        ["CfstTemplateUnavailable"] = "当前所选模板不可用或参数不完整，请更换或补全节点配置后重试。",
        ["CfstRunAlreadyActive"] = "已有正在进行的优选测速任务，请等待完成或先取消当前任务。",
        ["CfstTestingBlockedByTun"] = "检测到 TUN 路由处于活动状态，为避免测试流量被接管，请先关闭 TUN 后重新测速。",
        ["CfstEndpointUnavailable"] = "所选测速下载源不可用或响应异常，请检查网络或切换备选下载源后重试。",
        ["CfstSampleTimedOut"] = "单次样本下载超时，未能完成完整载荷校验。",
        ["CfstSampleFailed"] = "样本下载失败或载荷校验未通过。",
        ["CfstSampleCanceled"] = "样本测量已随任务取消。",
        ["CfstPortConflict"] = "本地代理端口被占用，请调整端口或退出冲突进程后重试。",
        ["CfstPermissionDenied"] = "当前权限不足，请以管理员身份运行后重试。",
        ["CfstRunStale"] = "当前优选结果已过期（模板变更或数据已刷新），请重新测速。",
        ["CfstNoPreferred"] = "本轮未产生可添加的优胜候选节点。",
        ["CfstCandidateUnavailable"] = "请选中本轮已通过两次完整实测的候选 IP。",
        ["CfstSaveFailed"] = "保存优选节点失败，请稍后重试。",
        ["CfstTlsVerifyFailed"] = "TLS 证书链或域名校验未通过。",
        ["CfstShortRead"] = "实收字节数不足，未通过完整载荷校验。"
    };

    public static string Resolve(CfstIssue? issue)
    {
        if (issue is null || string.IsNullOrWhiteSpace(issue.ResourceKey))
        {
            return string.Empty;
        }

        return ResolveKey(issue.ResourceKey);
    }

    public static string ResolveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        try
        {
            var fromResx = ResUI.ResourceManager.GetString(key, CultureInfo.CurrentUICulture);
            if (!string.IsNullOrWhiteSpace(fromResx))
            {
                return fromResx;
            }
        }
        catch
        {
            // Ignore missing resource key lookup errors and fall back to built-in Simplified Chinese copy.
        }

        return FallbackStrings.TryGetValue(key, out var fallback) ? fallback : key;
    }

    public static string FormatSessionState(ProxySessionState state) => state switch
    {
        ProxySessionState.Disconnected => "未连接",
        ProxySessionState.Connecting => "连接中",
        ProxySessionState.Connected => "已连接",
        ProxySessionState.Disconnecting => "断开中",
        ProxySessionState.Failed => "连接失败",
        _ => state.ToString()
    };

    public static string FormatSysProxyMode(ESysProxyType mode) => mode switch
    {
        ESysProxyType.ForcedClear => "清除系统代理",
        ESysProxyType.ForcedChange => "自动配置系统代理",
        ESysProxyType.Unchanged => "不改变系统代理",
        ESysProxyType.Pac => "PAC 模式",
        _ => mode.ToString()
    };

    public static string FormatStage(CfRunStage stage) => stage switch
    {
        CfRunStage.Queued => "准备中",
        CfRunStage.Screening => "CFST 初筛",
        CfRunStage.VerifyingTls => "TLS 校验",
        CfRunStage.MeasuringProxy => "代理实测",
        CfRunStage.Completed => "已完成",
        CfRunStage.Canceled => "已取消",
        CfRunStage.TimedOut => "已超时",
        CfRunStage.BlockedByTun => "受 TUN 阻塞",
        CfRunStage.Failed => "测速失败",
        _ => stage.ToString()
    };

    public static string FormatDownloadSource(CfDownloadSourceKind kind) => kind switch
    {
        CfDownloadSourceKind.Cloudflare => "Cloudflare Speed Test（默认 · 4 MiB）",
        CfDownloadSourceKind.HetznerFsn1 => "Hetzner FSN1（独立备选 · 4 MiB Range）",
        CfDownloadSourceKind.CustomExactLength => "自定义 HTTPS 源（精确长度）",
        CfDownloadSourceKind.CustomRange => "自定义 HTTPS 源（Range 分段）",
        _ => kind.ToString()
    };

    public static string FormatRecommendationTitle(CfRecommendationState state) => state switch
    {
        CfRecommendationState.CandidatePreferred => "发现更优候选 IP",
        CfRecommendationState.CandidatePreferredWithoutBaseline => "候选可用（缺少有效基线）",
        CfRecommendationState.CurrentLinePreferred => "本轮未发现更优 IP（当前线路占优）",
        CfRecommendationState.DomainBaselinePreferred => "本轮未发现更优 IP（域名基线占优）",
        CfRecommendationState.NoEligibleCandidate => "本轮无合格候选节点",
        _ => string.Empty
    };

    public static string FormatRecommendationDetail(CfRunSnapshot snapshot) => snapshot.Recommendation switch
    {
        CfRecommendationState.CandidatePreferred =>
            $"候选 {snapshot.PreferredAddress} 在两轮 4 MiB 代理实测中综合表现最佳（按 90% 吞吐门槛与平均 TTFB 规则胜出），可直接添加为本地优选节点。",
        CfRecommendationState.CandidatePreferredWithoutBaseline =>
            $"候选 {snapshot.PreferredAddress} 已通过两轮 4 MiB 完整实测，但域名基线与当前线路均不可比或失败；允许添加该节点，但不声称相对当前线路提速。",
        CfRecommendationState.CurrentLinePreferred =>
            "当前实际线路在两轮实测与 90% 门槛规则下排名第一，建议继续保留当前节点。",
        CfRecommendationState.DomainBaselinePreferred =>
            "域名基线在本轮实测中排名第一，当前未发现优于默认域名解析的候选 IP。",
        CfRecommendationState.NoEligibleCandidate =>
            "没有候选线路完整通过两次 4 MiB 实测。请检查网络、更换模板或切换下载源后重试。",
        _ => string.Empty
    };

    public static string FormatRoles(CfLineRole roles)
    {
        var tags = new List<string>(3);
        if (roles.HasFlag(CfLineRole.DomainBaseline))
        {
            tags.Add("域名基线");
        }
        if (roles.HasFlag(CfLineRole.CurrentIp))
        {
            tags.Add("当前 IP");
        }
        if (roles.HasFlag(CfLineRole.Candidate))
        {
            tags.Add("候选");
        }
        return tags.Count > 0 ? string.Join(" + ", tags) : "-";
    }

    public static string FormatSpeed(double? bytesPerSecond)
    {
        if (bytesPerSecond is null || bytesPerSecond <= 0)
        {
            return "-";
        }

        var value = bytesPerSecond.Value;
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s"];
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }

        return $"{value:F2} {units[index]}";
    }

    public static string FormatBytes(long? bytes)
    {
        if (bytes is null || bytes < 0)
        {
            return "-";
        }

        double value = bytes.Value;
        string[] units = ["B", "KB", "MB", "GB"];
        var index = 0;
        while (value >= 1024 && index < units.Length - 1)
        {
            value /= 1024;
            index++;
        }

        return $"{value:F2} {units[index]}";
    }

    public static string FormatMilliseconds(TimeSpan? duration)
    {
        if (duration is null)
        {
            return "-";
        }

        return $"{duration.Value.TotalMilliseconds:F0} ms";
    }

    public static string FormatTimer(TimeSpan? duration)
    {
        if (duration is null)
        {
            return "--:--";
        }

        var ts = duration.Value < TimeSpan.Zero ? TimeSpan.Zero : duration.Value;
        return $"{(int)ts.TotalMinutes:D2}:{ts.Seconds:D2}";
    }

    public static string FormatSampleSummary(CfSample? sample)
    {
        if (sample is null)
        {
            return "待采样";
        }

        if (sample.Status != CfSampleStatus.Completed)
        {
            var reason = Resolve(sample.Issue);
            var statusLabel = sample.Status switch
            {
                CfSampleStatus.TimedOut => "超时",
                CfSampleStatus.Canceled => "已取消",
                _ => "失败"
            };
            var summary = string.IsNullOrEmpty(reason) ? statusLabel : $"{statusLabel} ({reason})";
            return sample.ReceivedBytes > 0 ? $"{summary} · 已收 {FormatBytes(sample.ReceivedBytes)} / 4 MiB" : summary;
        }

        var speed = sample.BodyTime is { TotalSeconds: > 0 } body
            ? FormatSpeed(sample.ReceivedBytes / body.TotalSeconds)
            : "-";
        return $"TTFB {FormatMilliseconds(sample.FirstByteTime)} · {speed} · {FormatBytes(sample.ReceivedBytes)}";
    }
}
