using ServiceLib.Cfst;
using ServiceLib.Cfst.Preview;

namespace ServiceLib.Tests.Cfst;

public sealed class CfstRuntimeTests
{
    [Test]
    public async Task CancelDuringScreeningKeepsScreeningAsLastActiveStage()
    {
        var service = new PreviewCfOptimizationService();
        service.Show(CfRunStage.Screening);
        await service.CancelAsync(service.Snapshot!.RunId);

        await service.Snapshot!.Stage.Should().BeEqualTo(CfRunStage.Canceled);
        await service.Snapshot.LastActiveStage.Should().BeEqualTo(CfRunStage.Screening);
    }

    [Test]
    public async Task CurrentIpCandidateSharesSamplesAndPreservesBothRoles()
    {
        const string address = "192.0.2.10";
        var lines = CfstOptimizationService.BuildLines("example.com", address,
            [new(IPAddress.Parse(address), "192.0.2.0/24", 0, 25)]);

        await lines.Count.Should().BeEqualTo(2);
        await lines[1].Roles.Should().BeEqualTo(CfLineRole.CurrentIp | CfLineRole.Candidate);
    }

    [Test]
    public async Task IndependentXrayRoutesEachLoopbackInboundToItsOwnAddress()
    {
        var config = new Config { CoreBasicItem = new(), Mux4RayItem = new() };
        var node = new ProfileItem
        {
            ConfigType = EConfigType.VLESS,
            Address = "example.com",
            Port = 443,
            Password = "00000000-0000-0000-0000-000000000001",
            Network = "ws",
            StreamSecurity = "tls",
            Sni = "example.com"
        };
        node.SetTransportExtra(new() { Host = "example.com", Path = "/websocket" });
        node.SetProtocolExtra(new() { VlessEncryption = "none" });
        var xray = CfstXraySession.BuildConfig(config, node,
            [new(CfLineRole.DomainBaseline, "example.com", null, []), new(CfLineRole.Candidate, "192.0.2.15", "192.0.2.0/24", [])],
            [41028, 41029]);

        await xray.inbounds.All(inbound => inbound.listen == "127.0.0.1").Should().BeTrue();
        await xray.outbounds[0].protocol.Should().BeEqualTo("blackhole");
        await xray.outbounds[1].settings.address.Should().BeEqualTo(node.Address);
        await xray.outbounds[2].settings.address.Should().BeEqualTo("192.0.2.15");
        await xray.routing.rules[1].outboundTag.Should().BeEqualTo(xray.outbounds[2].tag);
        await xray.outbounds[2].streamSettings.tlsSettings.serverName.Should().BeEqualTo(node.Sni);
        await xray.outbounds[2].streamSettings.wsSettings.host.Should().BeEqualTo("example.com");
        await xray.outbounds[2].streamSettings.wsSettings.path.Should().BeEqualTo("/websocket");
    }

    [Test]
    public async Task RangeParserKeepsOnlyDistinctIpv4Networks()
    {
        var ranges = CfstScreening.ParseRanges("192.0.2.0/24\n2001:db8::/32\ninvalid\n0.0.0.0/0\n192.0.2.0/24");

        await ranges.Length.Should().BeEqualTo(1);
        await ranges[0].ToString().Should().BeEqualTo("192.0.2.0/24");
    }

    [Test]
    public async Task HetznerRequestIdentifiesTheClientAndRequestsExactlyFourMebibytes()
    {
        var source = CfstDownload.Resolve(CfDownloadSourceKind.HetznerFsn1, null)!;
        using var request = source.CreateRequest();

        await request.Headers.UserAgent.ToString().Should().BeEqualTo("CFST-Proxy/1.0");
        await request.Headers.Range!.ToString().Should().BeEqualTo("bytes=0-4194303");
        await request.Headers.AcceptEncoding.Single().Value.Should().BeEqualTo("identity");
    }

    [Test]
    public async Task DownloadFailsWhenItsDedicatedLoopbackPortStopsListening()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var endpoint = CfstDownload.Resolve(CfDownloadSourceKind.Cloudflare, null)!;
        var sample = await endpoint.MeasureAsync(1, port, CancellationToken.None);

        await sample.Status.Should().BeEqualTo(CfSampleStatus.Failed);
        await sample.ReceivedBytes.Should().BeEqualTo(0);
    }
}
