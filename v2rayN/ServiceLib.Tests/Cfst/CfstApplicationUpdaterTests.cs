#nullable enable

using ServiceLib.Cfst;

namespace ServiceLib.Tests.Cfst;

public sealed class CfstApplicationUpdaterTests
{
    [Test]
    public async Task NewerStableReleaseRequiresTheExactApplicationAsset()
    {
        var result = CfstApplicationUpdater.ReadRelease(Release("v1.1.0"), new Version(1, 0, 0, 0));

        await result!.Version.Should().BeEqualTo(new Version(1, 1, 0));
        await result.DownloadUri.Host.Should().BeEqualTo("github.com");
        await result.Size.Should().BeEqualTo(128_000_000L);
    }

    [Test]
    public async Task SameVersionOrPrereleaseDoesNotOfferAnUpdate()
    {
        var same = CfstApplicationUpdater.ReadRelease(Release("v1.0.0"), new Version(1, 0, 0, 0));
        var prerelease = CfstApplicationUpdater.ReadRelease(Release("v1.2.0", prerelease: true), new Version(1, 0, 0));

        await (same is null).Should().BeTrue();
        await (prerelease is null).Should().BeTrue();
    }

    [Test]
    public async Task UnsupportedAssetPathOrMissingDigestIsRejected()
    {
        var external = Release("v1.1.0").Replace("https://github.com/", "https://example.com/");
        var missingDigest = Release("v1.1.0").Replace("sha256:", "sha1:");

        await (Rejects(external)).Should().BeTrue();
        await (Rejects(missingDigest)).Should().BeTrue();
    }

    private static bool Rejects(string json)
    {
        try
        {
            _ = CfstApplicationUpdater.ReadRelease(json, new Version(1, 0, 0));
            return false;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }

    private static string Release(string tag, bool prerelease = false)
    {
        var filename = $"CFST-Proxy-{tag}-win-x64-App.exe";
        return JsonSerializer.Serialize(new
        {
            draft = false,
            prerelease,
            tag_name = tag,
            assets = new[]
            {
                new
                {
                    name = filename,
                    browser_download_url = $"https://github.com/{CfstApplicationUpdater.Repository}/releases/download/{tag}/{filename}",
                    size = 128_000_000,
                    digest = "sha256:" + new string('a', 64)
                }
            }
        });
    }
}
