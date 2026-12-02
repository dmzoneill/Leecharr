// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using NLog;
using NSubstitute;
using NSubstitute.Core;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Datastore;
using NzbDrone.Core.Messaging.Events;

namespace Leecharr.Core.Test.Configuration;

[TestFixture]
public class ConfigServiceTest
{
    private IBasicRepository<ConfigModel> repository = null!;
    private IEventAggregator eventAggregator = null!;
    private Logger logger = null!;
    private List<ConfigModel> store = null!;
    private ConfigService service = null!;

    private Action<CallInfo> onUpsertMany = null!;

    [SetUp]
    public void SetUp()
    {
        this.store = new List<ConfigModel>();
        this.repository = Substitute.For<IBasicRepository<ConfigModel>>();
        this.repository.All().Returns(_ => this.store.ToList());
        this.repository.Insert(Arg.Any<ConfigModel>()).Returns(call =>
        {
            var model = call.Arg<ConfigModel>();
            model.Id = this.store.Count + 1;
            this.store.Add(model);
            return model;
        });
        this.repository.Update(Arg.Any<ConfigModel>()).Returns(call =>
        {
            var model = call.Arg<ConfigModel>();
            var idx = this.store.FindIndex(m => m.Key.Equals(model.Key, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                this.store[idx] = model;
            }

            return model;
        });
        this.onUpsertMany = call =>
        {
            var toInsert = call.ArgAt<IEnumerable<ConfigModel>>(0);
            var toUpdate = call.ArgAt<IEnumerable<ConfigModel>>(1);

            if (toInsert != null)
            {
                foreach (var m in toInsert)
                {
                    m.Id = this.store.Count + 1;
                    this.store.Add(m);
                }
            }

            if (toUpdate != null)
            {
                foreach (var m in toUpdate)
                {
                    var idx = this.store.FindIndex(x => x.Key.Equals(m.Key, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0)
                    {
                        this.store[idx] = m;
                    }
                }
            }
        };
        this.repository.When(r => r.UpsertMany(Arg.Any<IEnumerable<ConfigModel>>(), Arg.Any<IEnumerable<ConfigModel>>()))
            .Do(call => this.onUpsertMany(call));

        this.eventAggregator = Substitute.For<IEventAggregator>();
        this.logger = LogManager.GetCurrentClassLogger();
        this.service = new ConfigService(this.repository, this.eventAggregator, this.logger);
    }

    [Test]
    public void Defaults_AreReturned_WhenStoreIsEmpty()
    {
        this.service.ActiveTorrentEngine.Should().Be("MonoTorrent");
        this.service.ActiveArchiveExtractor.Should().Be("SharpCompress");
        this.service.ActiveMediaInspector.Should().Be("TagLib");
        this.service.DiskWriteCacheSizeMb.Should().Be(128);
        this.service.DiskCacheBytes.Should().Be(128 * 1024 * 1024);
        this.service.ListeningPort.Should().Be(51413);
        this.service.EnableDht.Should().BeTrue();
        this.service.EnablePex.Should().BeTrue();
        this.service.EnableLpd.Should().BeTrue();
        this.service.EnableBep27PrivateTorrents.Should().BeTrue();
        this.service.MaxGlobalConnections.Should().Be(300);
        this.service.MaxActiveDownloads.Should().Be(3);
        this.service.DownloadQueueSize.Should().Be(3);
        this.service.MaxActiveUploads.Should().Be(3);
        this.service.SeedQueueSize.Should().Be(3);
        this.service.MaxActiveTorrents.Should().Be(0);
        this.service.MaxActiveMetadataDownloads.Should().Be(5);
        this.service.ThemeStyle.Should().Be("dark");
        this.service.AutoEnrichEnabled.Should().BeTrue();
        this.service.SchedulerMonday.Should().BeTrue();
        this.service.GlobalSeedRatioLimit.Should().Be(0.0);
        this.service.MaxConcurrentExtractions.Should().Be(2);
    }

    [Test]
    public void DiskCacheBytes_ReflectsCustomDiskWriteCacheSizeMb_WhenDiskCacheBytesUnset()
    {
        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "DiskWriteCacheSizeMb", 512 }
        });

        this.service.DiskWriteCacheSizeMb.Should().Be(512);
        this.service.DiskCacheBytes.Should().Be(512 * 1024 * 1024);
    }

    [Test]
    public void SaveConfigDictionary_InsertsNewValuesAndPublishesEvent()
    {
        var values = new Dictionary<string, object>
        {
            { "DownloadDir", "/media/downloads" },
            { "ListeningPort", 55000 },
            { "EnableDht", false },
            { "EnableBep27PrivateTorrents", false },
            { "GlobalSeedRatioLimit", 2.5 },
        };

        this.service.SaveConfigDictionary(values);

        this.service.DownloadDir.Should().Be("/media/downloads");
        this.service.IncompleteDownloadDir.Should().Be(Path.Combine("/media/downloads", "incomplete"));
        this.service.ListeningPort.Should().Be(55000);
        this.service.EnableDht.Should().BeFalse();
        this.service.EnableBep27PrivateTorrents.Should().BeFalse();
        this.service.GlobalSeedRatioLimit.Should().Be(2.5);

        this.eventAggregator.Received(1).PublishEvent(Arg.Any<ConfigSavedEvent>());
    }

    [Test]
    public void IncompleteDownloadDir_WhenUnset_UsesIncompleteSubfolderUnderDownloadDir()
    {
        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "DownloadDir", "/data/torrents" },
        });

        this.service.IncompleteDownloadDir.Should().Be(Path.Combine("/data/torrents", "incomplete"));
    }

    [Test]
    public void IncompleteDownloadDir_WhenExplicitlySet_ReturnsConfiguredPath()
    {
        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "DownloadDir", "/data/torrents" },
            { "IncompleteDownloadDir", "/scratch/incomplete" },
        });

        this.service.IncompleteDownloadDir.Should().Be("/scratch/incomplete");
    }

    [Test]
    public void SaveConfigDictionary_UpdatesExistingValues()
    {
        this.store.Add(new ConfigModel { Id = 1, Key = "DownloadDir", Value = "/old/path" });

        var values = new Dictionary<string, object>
        {
            { "DownloadDir", "/new/path" },
        };

        this.service.SaveConfigDictionary(values);

        this.service.DownloadDir.Should().Be("/new/path");
        this.repository.Received(1).UpsertMany(
            Arg.Is<IEnumerable<ConfigModel>>(ins => !ins.Any()),
            Arg.Is<IEnumerable<ConfigModel>>(upd => upd.Any(c => c.Key == "DownloadDir" && c.Value == "/new/path")));
    }

    [TestCase("/leecharr/", "/leecharr")]
    [TestCase("leecharr/", "/leecharr")]
    [TestCase("leecharr", "/leecharr")]
    [TestCase("/", "")]
    [TestCase("   ", "")]
    public void SaveConfigDictionary_SanitizesUrlBase_StripsTrailingSlashesAndEnsuresLeadingSlash(string inputUrlBase, string expectedUrlBase)
    {
        var values = new Dictionary<string, object>
        {
            { "UrlBase", inputUrlBase },
        };

        this.service.SaveConfigDictionary(values);

        this.store.Should().ContainSingle(c => c.Key == "UrlBase" && c.Value == expectedUrlBase);
    }

    [Test]
    public void SaveConfigDictionary_WhenRepositoryThrows_PropagatesExceptionWithoutUpdatingCache()
    {
        this.onUpsertMany = _ => throw new InvalidOperationException("Database connection lost");

        var values = new Dictionary<string, object>
        {
            { "ListeningPort", 60000 },
        };

        var act = () => this.service.SaveConfigDictionary(values);
        act.Should().Throw<InvalidOperationException>().WithMessage("Database connection lost");

        // Cache should retain original default value
        this.service.ListeningPort.Should().Be(51413);
    }

    [Test]
    public void GetValueTypes_HandlesParsingAndFallbacks()
    {
        this.store.Add(new ConfigModel { Key = "TestBoolTrue", Value = "true" });
        this.store.Add(new ConfigModel { Key = "TestBoolFalse", Value = "false" });
        this.store.Add(new ConfigModel { Key = "TestBoolInvalid", Value = "notabool" });
        this.store.Add(new ConfigModel { Key = "TestInt", Value = "42" });
        this.store.Add(new ConfigModel { Key = "TestIntInvalid", Value = "notanint" });
        this.store.Add(new ConfigModel { Key = "TestDouble", Value = "3.14159" });
        this.store.Add(new ConfigModel { Key = "TestDoubleInvalid", Value = "notadouble" });

        this.service.GetValueBoolean("TestBoolTrue", false).Should().BeTrue();
        this.service.GetValueBoolean("TestBoolFalse", true).Should().BeFalse();
        this.service.GetValueBoolean("TestBoolInvalid", true).Should().BeTrue();
        this.service.GetValueBoolean("NonExistent", false).Should().BeFalse();

        this.service.GetValueInt("TestInt", 0).Should().Be(42);
        this.service.GetValueInt("TestIntInvalid", 99).Should().Be(99);
        this.service.GetValueInt("NonExistent", 100).Should().Be(100);

        this.service.GetValueDouble("TestDouble", 0.0).Should().BeApproximately(3.14159, 0.0001);
        this.service.GetValueDouble("TestDoubleInvalid", 1.5).Should().Be(1.5);
        this.service.GetValueDouble("NonExistent", 2.0).Should().Be(2.0);
    }

    [Test]
    public void GetValueDouble_WhenStoredWithDotDecimal_UnderCommaCulture_ParsesCorrectly()
    {
        this.store.Add(new ConfigModel { Key = "GlobalSeedRatioLimit", Value = "1.5" });

        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            this.service.GlobalSeedRatioLimit.Should().Be(1.5);
            this.service.GetValueDouble("GlobalSeedRatioLimit", 0.0).Should().Be(1.5);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Test]
    public void GetValueDouble_WhenStoredWithCommaDecimal_UnderCommaCulture_ParsesCorrectly()
    {
        this.store.Add(new ConfigModel { Key = "GlobalSeedRatioLimit", Value = "1,5" });

        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            this.service.GlobalSeedRatioLimit.Should().Be(1.5);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Test]
    public void SaveConfigDictionary_UnderCommaCulture_StoresFloatingPointValuesWithInvariantFormat()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            this.service.SaveConfigDictionary(new Dictionary<string, object>
            {
                { "GlobalSeedRatioLimit", 1.5 },
                { "MalwareRiskThreshold", 0.7f },
                { "BehaviorVariation", 1.25m },
            });

            this.store.Should().Contain(m => m.Key == "GlobalSeedRatioLimit" && m.Value == "1.5");
            this.store.Should().Contain(m => m.Key == "MalwareRiskThreshold" && m.Value == "0.7");
            this.store.Should().Contain(m => m.Key == "BehaviorVariation" && m.Value == "1.25");
            this.service.GlobalSeedRatioLimit.Should().Be(1.5);
            this.service.MalwareRiskThreshold.Should().Be(0.7);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Test]
    public void DiskCacheBytes_WhenDiskWriteCacheSizeMbIsLarge_DoesNotOverflowInteger()
    {
        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "DiskWriteCacheSizeMb", 4096 },
        });

        this.service.DiskWriteCacheSizeMb.Should().Be(4096);
        this.service.DiskCacheBytes.Should().Be(4096L * 1024L * 1024L);
        this.service.DiskCacheBytes.Should().Be(4294967296L);
        this.service.DiskCacheBytes.Should().BePositive();
    }

    [Test]
    public void BitTorrentUserAgent_WhenCustomStringConfigured_ReturnsCustomStringWithoutPresetOverride()
    {
        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "BitTorrentUserAgent", "Leecharr/1.0" },
        });

        this.service.BitTorrentUserAgent.Should().Be("Leecharr/1.0");

        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "BitTorrentUserAgent", "MonoTorrent/3.0.0" },
        });

        this.service.BitTorrentUserAgent.Should().Be("MonoTorrent/3.0.0");
    }

    [Test]
    public void PeerIdPrefix_WhenCustomStringConfigured_ReturnsCustomStringWithoutPresetOverride()
    {
        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "PeerIdPrefix", "-LC1000-" },
        });

        this.service.PeerIdPrefix.Should().Be("-LC1000-");

        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "PeerIdPrefix", "-MO3002-" },
        });

        this.service.PeerIdPrefix.Should().Be("-MO3002-");
    }

    [Test]
    public void InstanceUuid_GeneratesAndPersists_WhenMissing()
    {
        var uuid = this.service.InstanceUuid;

        uuid.Should().NotBeNullOrWhiteSpace();
        Guid.TryParse(uuid, out _).Should().BeTrue();

        // Calling again returns the same persisted UUID
        var uuid2 = this.service.InstanceUuid;
        uuid2.Should().Be(uuid);
    }

    [Test]
    public void InstanceUuid_ConcurrentFirstAccess_ReturnsSameUuid()
    {
        var uuids = new ConcurrentBag<string>();

        Parallel.For(0, 32, _ => uuids.Add(this.service.InstanceUuid));

        uuids.Should().OnlyContain(u => u == uuids.First());
        this.store.Count(c => c.Key.Equals("InstanceUuid", StringComparison.OrdinalIgnoreCase)).Should().Be(1);
    }

    [Test]
    public void QueueLimitAliases_WhenNeitherKeyStored_ReturnSameDefault()
    {
        this.service.MaxActiveDownloads.Should().Be(this.service.DownloadQueueSize);
        this.service.MaxActiveUploads.Should().Be(this.service.SeedQueueSize);
    }

    [Test]
    public void QueueLimitAliases_WhenOnlyDownloadQueueSizeStored_ExposeSameValueOnBothGetters()
    {
        this.store.Add(new ConfigModel { Key = "DownloadQueueSize", Value = "7" });

        this.service.MaxActiveDownloads.Should().Be(7);
        this.service.DownloadQueueSize.Should().Be(7);
    }

    [Test]
    public void QueueLimitAliases_WhenOnlyMaxActiveDownloadsStored_ExposeSameValueOnBothGetters()
    {
        this.store.Add(new ConfigModel { Key = "MaxActiveDownloads", Value = "4" });

        this.service.MaxActiveDownloads.Should().Be(4);
        this.service.DownloadQueueSize.Should().Be(4);
    }

    [Test]
    public void QueueLimitAliases_WhenOnlySeedQueueSizeStored_ExposeSameValueOnBothGetters()
    {
        this.store.Add(new ConfigModel { Key = "SeedQueueSize", Value = "6" });

        this.service.MaxActiveUploads.Should().Be(6);
        this.service.SeedQueueSize.Should().Be(6);
    }

    [Test]
    public void ScriptTorrentDoneEnabled_WhenFlagUnset_MatchesFilenamePresence()
    {
        this.service.ScriptTorrentDoneEnabled.Should().BeFalse();

        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "ScriptTorrentDoneFilename", "/scripts/done.sh" },
        });

        this.service.ScriptTorrentDoneEnabled.Should().BeTrue();
    }

    [Test]
    public void ScriptTorrentDoneEnabled_WhenFlagStored_UsesStoredValue()
    {
        this.service.SaveConfigDictionary(new Dictionary<string, object>
        {
            { "ScriptTorrentDoneFilename", "/scripts/done.sh" },
            { "ScriptTorrentDoneEnabled", false },
        });

        this.service.ScriptTorrentDoneEnabled.Should().BeFalse();
    }
}
