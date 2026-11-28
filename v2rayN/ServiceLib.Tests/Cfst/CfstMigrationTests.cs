#nullable enable

using ServiceLib.Cfst;

namespace ServiceLib.Tests.Cfst;

public sealed class CfstMigrationTests
{
    [Test]
    public async Task FirstRunCopiesConsistentDataWhileSourceDatabaseIsOpen()
    {
        var workspace = Directory.CreateTempSubdirectory("cfst-migration-test-");
        try
        {
            var source = Directory.CreateDirectory(Path.Combine(workspace.FullName, "original"));
            var data = Directory.CreateDirectory(Path.Combine(workspace.FullName, "new-data"));
            const string config = "{\"IndexId\":\"selected\",\"SubIndexId\":\"test-sub\",\"TestExtra\":true}";
            File.WriteAllText(Path.Combine(source.FullName, Global.ConfigFileName), config);
            File.WriteAllText(Path.Combine(source.FullName, "custom.json"), "{\"outbounds\":[]}");

            using var originalDb = new SQLiteConnection(Path.Combine(source.FullName, "guiNDB.db"), false);
            originalDb.EnableWriteAheadLogging();
            originalDb.CreateTable<ProfileItem>();
            originalDb.CreateTable<SubItem>();
            originalDb.CreateTable<RoutingItem>();
            originalDb.CreateTable<DNSItem>();
            originalDb.Insert(new ProfileItem { IndexId = "selected", Address = "example.com", Subid = "test-sub" });
            originalDb.Insert(new ProfileItem { IndexId = "custom", ConfigType = EConfigType.Custom, Address = "custom.json" });
            originalDb.Insert(new SubItem { Id = "test-sub", Url = "https://example.com/sub" });
            originalDb.Insert(new RoutingItem { Id = "test-routing", RuleSet = "[]" });
            originalDb.Insert(new DNSItem { Id = "test-dns", NormalDNS = "{}" });

            var result = CfstMigration.ImportFirstRun(data.FullName, source.FullName);

            await result.Status.Should().BeEqualTo(CfstMigrationStatus.Migrated);
            await result.Profiles.Should().BeEqualTo(2);
            await result.Subscriptions.Should().BeEqualTo(1);
            await result.RoutingRules.Should().BeEqualTo(1);
            await result.DnsProfiles.Should().BeEqualTo(1);
            await result.HasSelectedProfile.Should().BeTrue();
            await result.MissingCustomFiles.Should().BeEqualTo(0);
            var target = Path.Combine(data.FullName, "guiConfigs");
            await File.ReadAllText(Path.Combine(target, Global.ConfigFileName)).Should().BeEqualTo(config);
            await File.ReadAllText(Path.Combine(target, "custom.json")).Should().BeEqualTo("{\"outbounds\":[]}");
            using var copiedDb = new SQLiteConnection(Path.Combine(target, "guiNDB.db"), SQLiteOpenFlags.ReadWrite, false);
            await copiedDb.Get<ProfileItem>("selected").Subid.Should().BeEqualTo("test-sub");
            await copiedDb.Get<RoutingItem>("test-routing").RuleSet.Should().BeEqualTo("[]");
            await copiedDb.Get<DNSItem>("test-dns").NormalDNS.Should().BeEqualTo("{}");
            copiedDb.Delete<ProfileItem>("custom");
            await originalDb.Table<ProfileItem>().Count().Should().BeEqualTo(2);

            var rerun = CfstMigration.ImportFirstRun(data.FullName, source.FullName);
            await rerun.Status.Should().BeEqualTo(CfstMigrationStatus.ExistingData);
            await copiedDb.Table<ProfileItem>().Count().Should().BeEqualTo(1);
        }
        finally
        {
            workspace.Delete(recursive: true);
        }
    }

    [Test]
    public async Task InvalidSourceDoesNotPublishPartialDataAndMayBeRetried()
    {
        var workspace = Directory.CreateTempSubdirectory("cfst-migration-test-");
        try
        {
            var source = Directory.CreateDirectory(Path.Combine(workspace.FullName, "original"));
            var data = Directory.CreateDirectory(Path.Combine(workspace.FullName, "new-data"));
            var configPath = Path.Combine(source.FullName, Global.ConfigFileName);
            File.WriteAllText(configPath, "{\"IndexId\":\"missing\"}");
            using var originalDb = new SQLiteConnection(Path.Combine(source.FullName, "guiNDB.db"), false);
            originalDb.CreateTable<ProfileItem>();
            originalDb.Insert(new ProfileItem { IndexId = "selected" });

            var failed = CfstMigration.ImportFirstRun(data.FullName, source.FullName);

            await failed.Status.Should().BeEqualTo(CfstMigrationStatus.Failed);
            await data.EnumerateFileSystemInfos().Count().Should().BeEqualTo(0);

            File.WriteAllText(configPath, "{\"IndexId\":\"selected\"}");
            var result = CfstMigration.ImportFirstRun(data.FullName, source.FullName);
            await result.Status.Should().BeEqualTo(CfstMigrationStatus.Migrated);
        }
        finally
        {
            workspace.Delete(recursive: true);
        }
    }
}
