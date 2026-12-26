// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Core.Bandwidth;
using NzbDrone.Core.BitTorrent;
using NzbDrone.Core.Categories;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Download;
using NzbDrone.Core.MediaEnrichment;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Tags;
using NzbDrone.Core.Torrents;
using NzbDrone.Core.Trackers;

namespace Leecharr.Core.Test.Torrents;

[TestFixture]
public class TorrentServiceTest
{
    private ITorrentRepository torrentRepository = null!;
    private ITorrentFileRepository fileRepository = null!;
    private ICategoryService categoryService = null!;
    private IMediaEnrichmentService mediaEnrichmentService = null!;
    private IConfigService configService = null!;
    private IDownloadEngine downloadEngine = null!;
    private IEventAggregator eventAggregator = null!;
    private ITrackerEntryRepository trackerEntryRepository = null!;
    private IStoragePathService storagePathService = null!;
    private ISpeedSchedulerService speedSchedulerService = null!;
    private ITagRepository tagRepository = null!;
    private TorrentService service = null!;

    [SetUp]
    public void SetUp()
    {
        this.torrentRepository = Substitute.For<ITorrentRepository>();
        this.fileRepository = Substitute.For<ITorrentFileRepository>();
        this.categoryService = Substitute.For<ICategoryService>();
        this.mediaEnrichmentService = Substitute.For<IMediaEnrichmentService>();
        this.configService = Substitute.For<IConfigService>();
        this.downloadEngine = Substitute.For<IDownloadEngine>();
        this.eventAggregator = Substitute.For<IEventAggregator>();
        this.trackerEntryRepository = Substitute.For<ITrackerEntryRepository>();
        this.storagePathService = Substitute.For<IStoragePathService>();
        this.speedSchedulerService = Substitute.For<ISpeedSchedulerService>();
        this.tagRepository = Substitute.For<ITagRepository>();

        this.speedSchedulerService.ResolveEffectiveDownloadLimit(Arg.Any<int>(), Arg.Any<int>())
            .Returns(callInfo =>
            {
                var t = callInfo.ArgAt<int>(0);
                var c = callInfo.ArgAt<int>(1);
                return t > 0 ? t : c;
            });
        this.speedSchedulerService.ResolveEffectiveUploadLimit(Arg.Any<int>(), Arg.Any<int>())
            .Returns(callInfo =>
            {
                var t = callInfo.ArgAt<int>(0);
                var c = callInfo.ArgAt<int>(1);
                return t > 0 ? t : c;
            });

        this.categoryService.GetSavePathForCategory(Arg.Any<string>()).Returns("/downloads");
        this.configService.DefaultCategory.Returns("default");
        this.configService.AutoEnrichEnabled.Returns(false);
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            var t = callInfo.Arg<Torrent>();
            if (t.Id == 0)
            {
                t.Id = 1;
            }

            return t;
        });

        this.service = new TorrentService(
            this.torrentRepository,
            this.fileRepository,
            this.categoryService,
            this.mediaEnrichmentService,
            this.configService,
            this.downloadEngine,
            this.eventAggregator,
            this.trackerEntryRepository,
            queueManagerService: null,
            storagePathService: this.storagePathService,
            speedSchedulerService: this.speedSchedulerService,
            tagRepository: this.tagRepository);
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_CalculatesContinuousBytePieceOffsets()
    {
        var parsed = new ParsedTorrent
        {
            InfoHash = "1234567890abcdef1234567890abcdef12345678",
            Name = "MultiFileTorrent",
            PieceLength = 1000, // 1000 bytes per piece
            TotalSize = 3500,
            Files = new List<ParsedTorrentFile>
            {
                new() { Path = "file1.txt", Size = 500 },  // bytes 0-499: piece 0 (count 1)
                new() { Path = "file2.txt", Size = 1200 }, // bytes 500-1699: piece 0 to piece 1 (count 2)
                new() { Path = "file3.txt", Size = 1800 } // bytes 1700-3499: piece 1 to piece 3 (count 3)
            },
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            var t = callInfo.Arg<Torrent>();
            t.Id = 42;
            return t;
        });

        var insertedFiles = new List<TorrentFile>();
        this.fileRepository.Insert(Arg.Do<TorrentFile>(f => insertedFiles.Add(f)));
        this.fileRepository.InsertMany(Arg.Do<IEnumerable<TorrentFile>>(files => insertedFiles.AddRange(files)));

        var result = await this.service.AddFromParsedTorrentAsync(parsed, "movies", "/downloads/movies", false, Array.Empty<byte>());

        result.Should().NotBeNull();
        result.Id.Should().Be(42);

        insertedFiles.Should().HaveCount(3);

        // File 1: size 500 -> startPiece 0, count 1
        insertedFiles[0].PieceOffset.Should().Be(0);
        insertedFiles[0].PieceCount.Should().Be(1);
        insertedFiles[0].Priority.Should().Be(3);

        // File 2: size 1200 (bytes 500-1699) -> startPiece 0, endPiece 1, count 2
        insertedFiles[1].PieceOffset.Should().Be(0);
        insertedFiles[1].PieceCount.Should().Be(2);
        insertedFiles[1].Priority.Should().Be(3);

        // File 3: size 1800 (bytes 1700-3499) -> startPiece 1, endPiece 3, count 3
        insertedFiles[2].PieceOffset.Should().Be(1);
        insertedFiles[2].PieceCount.Should().Be(3);
        insertedFiles[2].Priority.Should().Be(3);
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenV2PieceLayout_AssignsPerFilePieceIndices()
    {
        const int pieceLength = 16384;
        var parsed = new ParsedTorrent
        {
            InfoHash = "abcdefabcdefabcdefabcdefabcdefabcdefabcd",
            V2InfoHash = "abcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcdefabcd",
            UsesV2PieceLayout = true,
            Name = "V2MultiFile",
            PieceLength = pieceLength,
            PieceCount = 2,
            TotalSize = 2,
            Files = new List<ParsedTorrentFile>
            {
                new() { Path = "a.bin", Size = 1, ByteOffset = 0 },
                new() { Path = "b.bin", Size = 1, ByteOffset = pieceLength },
            },
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            var t = callInfo.Arg<Torrent>();
            t.Id = 99;
            return t;
        });

        var insertedFiles = new List<TorrentFile>();
        this.fileRepository.InsertMany(Arg.Do<IEnumerable<TorrentFile>>(files => insertedFiles.AddRange(files)));

        await this.service.AddFromParsedTorrentAsync(parsed, "movies", "/downloads/movies", false, Array.Empty<byte>());

        insertedFiles.Should().HaveCount(2);
        insertedFiles[0].PieceOffset.Should().Be(0);
        insertedFiles[0].PieceCount.Should().Be(1);
        insertedFiles[0].ByteOffset.Should().Be(0);
        insertedFiles[1].PieceOffset.Should().Be(1);
        insertedFiles[1].PieceCount.Should().Be(1);
        insertedFiles[1].ByteOffset.Should().Be(pieceLength);
    }

    [Test]
    public async Task RenameFileAsync_WhenEngineSucceeds_UpdatesDatabaseRecord()
    {
        var file = new TorrentFile { Id = 10, TorrentId = 42, Path = "folder/old_video.mkv" };
        this.fileRepository.GetByTorrentId(42).Returns(new List<TorrentFile> { file });
        this.downloadEngine.RenameFileAsync(42, "folder/old_video.mkv", "folder/new_video.mkv").Returns(true);

        var result = await this.service.RenameFileAsync(42, "folder/old_video.mkv", "folder/new_video.mkv");

        result.Should().BeTrue();
        file.Path.Should().Be("folder/new_video.mkv");
        this.fileRepository.Received(1).Update(file);
    }

    [Test]
    public async Task RenameFolderAsync_WhenEngineSucceeds_UpdatesAllSubpathRecords()
    {
        var file1 = new TorrentFile { Id = 10, TorrentId = 42, Path = "Season 1/Episode 1.mkv" };
        var file2 = new TorrentFile { Id = 11, TorrentId = 42, Path = "Season 1/Episode 2.mkv" };
        var file3 = new TorrentFile { Id = 12, TorrentId = 42, Path = "Other/Bonus.mkv" };

        this.fileRepository.GetByTorrentId(42).Returns(new List<TorrentFile> { file1, file2, file3 });
        this.downloadEngine.RenameFolderAsync(42, "Season 1", "S01").Returns(true);

        var result = await this.service.RenameFolderAsync(42, "Season 1", "S01");

        result.Should().BeTrue();
        file1.Path.Should().Be("S01/Episode 1.mkv");
        file2.Path.Should().Be("S01/Episode 2.mkv");
        file3.Path.Should().Be("Other/Bonus.mkv");
        this.fileRepository.Received(1).Update(file1);
        this.fileRepository.Received(1).Update(file2);
        this.fileRepository.DidNotReceive().Update(file3);
    }

    [Test]
    public async Task SetSuperSeedingAsync_WhenCompletedAndSeeding_UpdatesTorrentAndEngine()
    {
        var torrent = new Torrent { Id = 42, Name = "test", InitialSeeding = false, Progress = 1.0, Status = TorrentStatus.Seeding };
        this.torrentRepository.Get(42).Returns(torrent);

        await this.service.SetSuperSeedingAsync(42, true);

        torrent.InitialSeeding.Should().BeTrue();
        this.torrentRepository.Received(1).Update(torrent);
        await this.downloadEngine.Received(1).SetSuperSeedingAsync(42, true);
    }

    [Test]
    public async Task SetSuperSeedingAsync_WhenIncompleteOrNotSeeding_ThrowsInvalidOperationException()
    {
        var incompleteTorrent = new Torrent { Id = 43, Name = "incomplete", InitialSeeding = false, Progress = 0.5, Status = TorrentStatus.Downloading };
        this.torrentRepository.Get(43).Returns(incompleteTorrent);

        var act1 = () => this.service.SetSuperSeedingAsync(43, true);
        await act1.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Super seeding can only be enabled for 100% completed seeding torrents.");

        var erroredTorrent = new Torrent { Id = 44, Name = "errored", InitialSeeding = false, Progress = 1.0, Status = TorrentStatus.Error };
        this.torrentRepository.Get(44).Returns(erroredTorrent);

        var act2 = () => this.service.SetSuperSeedingAsync(44, true);
        await act2.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Super seeding can only be enabled for 100% completed seeding torrents.");
    }

    [Test]
    public async Task SetSuperSeedingAsync_WhenDisabling_AllowsOnAnyTorrent()
    {
        var torrent = new Torrent { Id = 45, Name = "incomplete", InitialSeeding = true, Progress = 0.5, Status = TorrentStatus.Downloading };
        this.torrentRepository.Get(45).Returns(torrent);

        await this.service.SetSuperSeedingAsync(45, false);

        torrent.InitialSeeding.Should().BeFalse();
        this.torrentRepository.Received(1).Update(torrent);
        await this.downloadEngine.Received(1).SetSuperSeedingAsync(45, false);
    }

    [Test]
    public async Task DeleteAsync_WhenTorrentNameIsTraversalSequence_DoesNotDeleteDownloadRoot()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "leecharr_delete_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var subDir = Path.Combine(tempRoot, "subfolder");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(subDir, "payload.txt"), "content");

        try
        {
            var torrent = new Torrent
            {
                Id = 100,
                Name = "..",
                SavePath = tempRoot,
                InfoHash = "aabbccddeeff00112233445566778899aabbccdd",
            };
            this.torrentRepository.Get(100).Returns(torrent);

            await this.service.DeleteAsync(100, deleteFiles: true);

            // Neither the root directory nor its contents should have been deleted
            Directory.Exists(tempRoot).Should().BeTrue();
            Directory.Exists(subDir).Should().BeTrue();
            File.Exists(Path.Combine(subDir, "payload.txt")).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Test]
    public async Task DeleteAsync_CompactsQueuePositionsAfterDeletion()
    {
        var deleted = new Torrent
        {
            Id = 201,
            Name = "deleted",
            QueuePosition = 2,
            SavePath = "/downloads",
        };
        var remainingFirst = new Torrent
        {
            Id = 202,
            Name = "first",
            QueuePosition = 1,
        };
        var remainingThird = new Torrent
        {
            Id = 203,
            Name = "third",
            QueuePosition = 3,
        };

        this.torrentRepository.Get(201).Returns(deleted);
        this.torrentRepository.All().Returns(new[] { remainingFirst, remainingThird });

        await this.service.DeleteAsync(201);

        remainingFirst.QueuePosition.Should().Be(1);
        remainingThird.QueuePosition.Should().Be(2);
        this.torrentRepository.Received(1).UpdateMany(
            Arg.Is<IEnumerable<Torrent>>(items => items.Count() == 1 && items.Single().Id == 203));
    }

    [Test]
    public async Task DeleteAsync_WhenTorrentFolderIsStrictSubPath_DeletesFilesProperly()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "leecharr_delete_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var subDir = Path.Combine(tempRoot, "my_torrent_folder");
        Directory.CreateDirectory(subDir);
        File.WriteAllText(Path.Combine(subDir, "file.txt"), "content");

        try
        {
            var torrent = new Torrent
            {
                Id = 101,
                Name = "my_torrent_folder",
                SavePath = tempRoot,
                InfoHash = "11223344556677889900aabbccddeeff00112233",
            };
            this.torrentRepository.Get(101).Returns(torrent);

            await this.service.DeleteAsync(101, deleteFiles: true);

            // Subfolder should be deleted, but parent root directory remains
            Directory.Exists(subDir).Should().BeFalse();
            Directory.Exists(tempRoot).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Test]
    public async Task DeleteAsync_WhenSavePathPointsDirectlyToTorrentFolder_DeletesFolderAndContents()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "leecharr_delete_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var torrentDir = Path.Combine(tempRoot, "MyShow");
        Directory.CreateDirectory(torrentDir);
        var payload = Path.Combine(torrentDir, "episode1.mkv");
        File.WriteAllText(payload, "video-data");

        try
        {
            var torrent = new Torrent
            {
                Id = 102,
                Name = "MyShow",
                SavePath = torrentDir,
                InfoHash = "11223344556677889900aabbccddeeff00112244",
                Progress = 1.0,
                Status = TorrentStatus.Seeding,
            };
            this.torrentRepository.Get(102).Returns(torrent);

            await this.service.DeleteAsync(102, deleteFiles: true);

            Directory.Exists(torrentDir).Should().BeFalse();
            File.Exists(payload).Should().BeFalse();
            Directory.Exists(tempRoot).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Test]
    public async Task DeleteAsync_WhenSavePathPointsDirectlyToSingleFile_DeletesFileProperly()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "leecharr_delete_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var singleFile = Path.Combine(tempRoot, "SingleMovie.mkv");
        File.WriteAllText(singleFile, "movie-data");

        try
        {
            var torrent = new Torrent
            {
                Id = 103,
                Name = "SingleMovie.mkv",
                SavePath = singleFile,
                InfoHash = "11223344556677889900aabbccddeeff00112255",
                Progress = 1.0,
                Status = TorrentStatus.Seeding,
            };
            this.torrentRepository.Get(103).Returns(torrent);

            await this.service.DeleteAsync(103, deleteFiles: true);

            File.Exists(singleFile).Should().BeFalse();
            Directory.Exists(tempRoot).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Test]
    public async Task DeleteAsync_WhenTorrentHasIndividualFiles_DeletesAllFilesOnDisk()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "leecharr_delete_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var file1 = Path.Combine(tempRoot, "track1.flac");
        var file2 = Path.Combine(tempRoot, "track2.flac");
        File.WriteAllText(file1, "audio1");
        File.WriteAllText(file2, "audio2");

        try
        {
            var torrent = new Torrent
            {
                Id = 104,
                Name = "Album",
                SavePath = tempRoot,
                InfoHash = "11223344556677889900aabbccddeeff00112266",
                Progress = 1.0,
                Status = TorrentStatus.Seeding,
            };
            this.torrentRepository.Get(104).Returns(torrent);
            this.fileRepository.GetByTorrentId(104).Returns(new List<TorrentFile>
            {
                new() { TorrentId = 104, Path = "track1.flac", Size = 100 },
                new() { TorrentId = 104, Path = "track2.flac", Size = 100 },
            });

            await this.service.DeleteAsync(104, deleteFiles: true);

            File.Exists(file1).Should().BeFalse();
            File.Exists(file2).Should().BeFalse();
            Directory.Exists(tempRoot).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [TestCase("../../etc/cron.d/payload.sh")]
    [TestCase("/etc/shadow")]
    [TestCase("..")]
    [TestCase(".")]
    [TestCase("folder/../escape.mkv")]
    [TestCase("evil\0file.mkv")]
    public async Task RenameFileAsync_WhenNewPathIsTraversalOrAbsolute_ReturnsFalseWithoutCallingEngine(string badPath)
    {
        var torrent = new Torrent { Id = 42, SavePath = "/downloads" };
        this.torrentRepository.Get(42).Returns(torrent);

        var result = await this.service.RenameFileAsync(42, "valid/old.mkv", badPath);

        result.Should().BeFalse();
        await this.downloadEngine.DidNotReceive().RenameFileAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<string>());
    }

    [TestCase("../S01")]
    [TestCase("/etc/cron.d")]
    [TestCase("..")]
    [TestCase(".")]
    [TestCase("folder/../evil")]
    [TestCase("evil\0folder")]
    public async Task RenameFolderAsync_WhenNewPathIsTraversalOrAbsolute_ReturnsFalseWithoutCallingEngine(string badPath)
    {
        var torrent = new Torrent { Id = 42, SavePath = "/downloads" };
        this.torrentRepository.Get(42).Returns(torrent);

        var result = await this.service.RenameFolderAsync(42, "Season 1", badPath);

        result.Should().BeFalse();
        await this.downloadEngine.DidNotReceive().RenameFolderAsync(Arg.Any<int>(), Arg.Any<string>(), Arg.Any<string>());
    }

    [TestCase("/downloads", "/downloads/movie", true)]
    [TestCase("/downloads", "/downloads/movie/sub/file.txt", true)]
    [TestCase("/downloads", "/downloads", false)]
    [TestCase("/downloads", "/downloads/", false)]
    [TestCase("/downloads", "/downloads/..", false)]
    [TestCase("/downloads", "/downloads/../etc/passwd", false)]
    [TestCase("/downloads", "/downloads_other/movie", false)]
    [TestCase("/downloads", "/etc/shadow", false)]
    [TestCase("/downloads", "", false)]
    [TestCase("/downloads", null, false)]
    [TestCase("", "/downloads/movie", false)]
    [TestCase(null, "/downloads/movie", false)]
    public void IsStrictSubPath_ValidatesContainmentCorrectly(string basePath, string targetPath, bool expected)
    {
        TorrentService.IsStrictSubPath(basePath, targetPath).Should().Be(expected);
    }

    [Test]
    public async Task DeleteAsync_WhenCalledConcurrentlyForSameTorrent_ExecutesSafelyWithoutDoubleDeletion()
    {
        var torrent = new Torrent
        {
            Id = 200,
            Name = "concurrent_test",
            SavePath = "/downloads",
            InfoHash = "1234567890abcdef1234567890abcdef12345678",
        };

        var isDeleted = false;
        this.torrentRepository.Get(200).Returns(_ => isDeleted ? null : torrent);
        this.torrentRepository.When(x => x.Delete(200)).Do(_ => isDeleted = true);
        this.downloadEngine.RemoveTorrentAsync(200, Arg.Any<bool>())
            .Returns(async _ => await Task.Delay(50));

        var task1 = this.service.DeleteAsync(200, deleteFiles: false);
        var task2 = this.service.DeleteAsync(200, deleteFiles: false);

        await Task.WhenAll(task1, task2);

        await this.downloadEngine.Received(1).RemoveTorrentAsync(200, false);
        this.torrentRepository.Received(1).Delete(200);
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentDeletedEvent>(e => e.Torrent.Id == 200));
    }

    [Test]
    public async Task DeleteAsync_WhenTorrentIsAlreadyDeleted_ReturnsImmediatelyWithoutCallingEngineOrRepos()
    {
        this.torrentRepository.Get(999).Returns((Torrent)null);

        await this.service.DeleteAsync(999, deleteFiles: true);

        await this.downloadEngine.DidNotReceive().RemoveTorrentAsync(Arg.Any<int>(), Arg.Any<bool>());
        this.torrentRepository.DidNotReceive().Delete(Arg.Any<int>());
        this.fileRepository.DidNotReceive().DeleteByTorrentId(Arg.Any<int>());
    }

    [Test]
    public async Task DeleteAsync_WhenEngineRemoveFails_DoesNotDeleteFilesOrRepository()
    {
        var torrent = new Torrent
        {
            Id = 302,
            Name = "EngineRemoveFailed",
            SavePath = "/downloads",
            InfoHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
        };
        this.torrentRepository.Get(302).Returns(torrent);
        this.downloadEngine.RemoveTorrentAsync(302, true)
            .Returns<Task>(_ => throw new InvalidOperationException("engine remove failed"));

        await this.service.DeleteAsync(302, deleteFiles: true);

        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentDeletedEvent>());
        this.fileRepository.DidNotReceive().DeleteByTorrentId(Arg.Any<int>());
        this.torrentRepository.DidNotReceive().Delete(Arg.Any<int>());
    }

    [Test]
    public async Task DeleteAsync_PublishesTorrentDeletedEvent_BeforeDeletingChildEntitiesAndCache()
    {
        var torrent = new Torrent
        {
            Id = 301,
            Name = "OrderTestTorrent",
            InfoHash = "1111222233334444555566667777888899990000",
        };
        this.torrentRepository.Get(301).Returns(torrent);

        await this.service.DeleteAsync(301, deleteFiles: false);

        Received.InOrder(() =>
        {
            this.eventAggregator.PublishEvent(Arg.Is<TorrentDeletedEvent>(e => e.Torrent.Id == 301));
            this.fileRepository.DeleteByTorrentId(301);
            this.mediaEnrichmentService.DeleteMetadata(301);
            this.mediaEnrichmentService.CleanupTorrentCache(301);
            this.torrentRepository.Delete(301);
        });
    }

    [Test]
    public async Task DeleteAsync_WhenDeleteFilesIsTrue_DeletesDiskFilesBeforeDeletingRepositoryRecords()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "leecharr_atomic_delete_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var subDir = Path.Combine(tempRoot, "atomic_torrent");
        Directory.CreateDirectory(subDir);
        var payloadFile = Path.Combine(subDir, "payload.bin");
        File.WriteAllText(payloadFile, "payload data");

        try
        {
            var torrent = new Torrent
            {
                Id = 401,
                Name = "atomic_torrent",
                SavePath = tempRoot,
                InfoHash = "1234567890123456789012345678901234567890",
            };
            this.torrentRepository.Get(401).Returns(torrent);

            var fileDeletedBeforeRepoDelete = false;
            this.torrentRepository.When(r => r.Delete(401)).Do(_ =>
            {
                fileDeletedBeforeRepoDelete = !File.Exists(payloadFile);
            });

            await this.service.DeleteAsync(401, deleteFiles: true);

            fileDeletedBeforeRepoDelete.Should().BeTrue("disk payload must be cleaned up before repository deletion");
            this.torrentRepository.Received(1).Delete(401);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Test]
    public async Task DeleteAsync_WhenDeletingIncompleteTorrent_PurgesIncompleteDirectoryChunks()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "leecharr_incomplete_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var incompleteDir = Path.Combine(tempRoot, "incomplete");
        Directory.CreateDirectory(incompleteDir);

        var incompleteSubDir = Path.Combine(incompleteDir, "incomplete_torrent");
        Directory.CreateDirectory(incompleteSubDir);
        File.WriteAllText(Path.Combine(incompleteSubDir, "chunk.part"), "data");

        var incompleteSingleFile = Path.Combine(incompleteDir, "incomplete_torrent.!mt");
        File.WriteAllText(incompleteSingleFile, "single chunk");

        this.storagePathService.GetIncompleteDirectory().Returns(incompleteDir);

        try
        {
            var torrent = new Torrent
            {
                Id = 201,
                Name = "incomplete_torrent",
                Progress = 0.45,
                Status = TorrentStatus.Downloading,
                SavePath = tempRoot,
                InfoHash = "abcdef1234567890abcdef1234567890abcdef12",
            };
            this.torrentRepository.Get(201).Returns(torrent);

            await this.service.DeleteAsync(201, deleteFiles: true);

            Directory.Exists(incompleteSubDir).Should().BeFalse();
            File.Exists(incompleteSingleFile).Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Test]
    public async Task DeleteAsync_WhenFileIsLockedInitially_RetriesAndDeletesSuccessfully()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "leecharr_lock_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        var torrentFolder = Path.Combine(tempRoot, "locked_torrent");
        Directory.CreateDirectory(torrentFolder);
        var payloadFile = Path.Combine(torrentFolder, "payload.bin");
        File.WriteAllBytes(payloadFile, new byte[1024]);

        var lockStream = new FileStream(payloadFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            lockStream.Dispose();
        });

        try
        {
            var torrent = new Torrent
            {
                Id = 202,
                Name = "locked_torrent",
                Progress = 1.0,
                Status = TorrentStatus.Seeding,
                SavePath = tempRoot,
                InfoHash = "5566778899aabbccddeeff001122334455667788",
            };
            this.torrentRepository.Get(202).Returns(torrent);

            await this.service.DeleteAsync(202, deleteFiles: true);

            Directory.Exists(torrentFolder).Should().BeFalse();
            File.Exists(payloadFile).Should().BeFalse();
        }
        finally
        {
            lockStream.Dispose();
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, true);
            }
        }
    }

    [Test]
    public void SyncWithEngine_WhenTaskIsStalled_UpdatesTorrentStatusToStalledWithoutDuplicateHealthIssueEvent()
    {
        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Stalled);
        task.ErrorMessage.Returns("Tracker failure: http://tracker.example.com/announce: Offline");
        task.Progress.Returns(0.25);
        task.DownloadedBytes.Returns(1024);
        task.UploadedBytes.Returns(0);
        task.DownloadSpeed.Returns(0);
        task.UploadSpeed.Returns(0);
        task.ConnectedSeeders.Returns(0);
        task.ConnectedLeechers.Returns(0);

        var torrent = new Torrent
        {
            Id = 301,
            Name = "Stalled ISO",
            Status = TorrentStatus.Downloading,
            Progress = 0.25,
            QueuePosition = 1,
            InfoHash = "1122334455667788990011223344556677889900",
        };

        this.torrentRepository.Get(301).Returns(torrent);
        this.downloadEngine.GetTask(301).Returns(task);

        var result = this.service.Get(301);

        result.Should().NotBeNull();
        result.Status.Should().Be(TorrentStatus.Stalled);
        result.ErrorMessage.Should().Be("Tracker failure: http://tracker.example.com/announce: Offline");

        this.torrentRepository.Received(1).Update(Arg.Is<Torrent>(t =>
            t.Id == 301 &&
            t.Status == TorrentStatus.Stalled &&
            t.ErrorMessage == "Tracker failure: http://tracker.example.com/announce: Offline"));

        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentStatusChangedEvent>(e =>
            e.Torrent.Id == 301 &&
            e.OldStatus == TorrentStatus.Downloading &&
            e.NewStatus == TorrentStatus.Stalled));

        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<HealthIssueEvent>());
    }

    [Test]
    public void SyncWithEngine_WhenTaskRecoversFromStalled_RestoresDownloadingWithoutDuplicateHealthIssueEvent()
    {
        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Downloading);
        task.ErrorMessage.Returns((string)null);
        task.Progress.Returns(0.30);
        task.DownloadedBytes.Returns(2048);
        task.UploadedBytes.Returns(0);
        task.DownloadSpeed.Returns(50000);
        task.UploadSpeed.Returns(0);
        task.ConnectedSeeders.Returns(5);
        task.ConnectedLeechers.Returns(2);

        var torrent = new Torrent
        {
            Id = 302,
            Name = "Recovered ISO",
            Status = TorrentStatus.Stalled,
            ErrorMessage = "Tracker failure: Offline",
            Progress = 0.25,
            QueuePosition = 1,
            InfoHash = "2233445566778899001122334455667788990011",
        };

        this.torrentRepository.Get(302).Returns(torrent);
        this.downloadEngine.GetTask(302).Returns(task);

        var result = this.service.Get(302);

        result.Should().NotBeNull();
        result.Status.Should().Be(TorrentStatus.Downloading);
        result.ErrorMessage.Should().BeNull();

        this.torrentRepository.Received(1).Update(Arg.Is<Torrent>(t =>
            t.Id == 302 &&
            t.Status == TorrentStatus.Downloading &&
            t.ErrorMessage == null));

        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentStatusChangedEvent>(e =>
            e.Torrent.Id == 302 &&
            e.OldStatus == TorrentStatus.Stalled &&
            e.NewStatus == TorrentStatus.Downloading));

        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<HealthIssueEvent>());
    }

    [Test]
    public async Task SetLocationAsync_WhenMoveFilesIsTrue_InvokesEngineAndUpdatesSavePathAndPublishesEvent()
    {
        var torrent = new Torrent
        {
            Id = 1,
            Name = "Test Torrent",
            SavePath = "/downloads/old",
        };

        this.torrentRepository.Get(1).Returns(torrent);

        await this.service.SetLocationAsync(1, "/downloads/new", moveFiles: true);

        await this.downloadEngine.Received(1).MoveTorrentFilesAsync(1, "/downloads/new");
        this.torrentRepository.Received(1).Update(Arg.Is<Torrent>(t => t.Id == 1 && t.SavePath == "/downloads/new"));
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e => e.Torrent.Id == 1 && e.Torrent.SavePath == "/downloads/new"));
    }

    [Test]
    public async Task SetDownloadPathAsync_UpdatesDownloadPathWithoutChangingSavePath()
    {
        var torrent = new Torrent
        {
            Id = 11,
            Name = "Download Path Torrent",
            SavePath = "/downloads/completed",
        };

        this.torrentRepository.Get(11).Returns(torrent);

        await this.service.SetDownloadPathAsync(11, "/downloads/incomplete", moveFiles: false);

        await this.downloadEngine.Received(1).SetTorrentDownloadPathAsync(11, "/downloads/incomplete", false);
        this.torrentRepository.Received(1).Update(Arg.Is<Torrent>(t =>
            t.Id == 11 &&
            t.DownloadPath == "/downloads/incomplete" &&
            t.SavePath == "/downloads/completed"));
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e =>
            e.Torrent.Id == 11 &&
            e.Torrent.DownloadPath == "/downloads/incomplete" &&
            e.Torrent.SavePath == "/downloads/completed"));
    }

    [Test]
    public async Task SetLocationAsync_WhenMoveFilesIsFalse_UpdatesSavePathWithoutInvokingEngine()
    {
        var torrent = new Torrent
        {
            Id = 2,
            Name = "Another Torrent",
            SavePath = "/downloads/old",
        };

        this.torrentRepository.Get(2).Returns(torrent);

        await this.service.SetLocationAsync(2, "/downloads/new", moveFiles: false);

        await this.downloadEngine.DidNotReceive().MoveTorrentFilesAsync(Arg.Any<int>(), Arg.Any<string>());
        this.torrentRepository.Received(1).Update(Arg.Is<Torrent>(t => t.Id == 2 && t.SavePath == "/downloads/new"));
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e => e.Torrent.Id == 2 && e.Torrent.SavePath == "/downloads/new"));
    }

    [Test]
    public async Task SetLocationAsync_WhenSavePathIsSame_DoesNothing()
    {
        var torrent = new Torrent
        {
            Id = 3,
            Name = "Same Path Torrent",
            SavePath = "/downloads/same",
        };

        this.torrentRepository.Get(3).Returns(torrent);

        await this.service.SetLocationAsync(3, "/downloads/same", moveFiles: true);

        await this.downloadEngine.DidNotReceive().MoveTorrentFilesAsync(Arg.Any<int>(), Arg.Any<string>());
        this.torrentRepository.DidNotReceive().Update(Arg.Any<Torrent>());
    }

    [Test]
    public async Task SetLocationAsync_WhenEngineMoveThrows_RollsBackFilesToOldSavePathAndRethrows()
    {
        var torrent = new Torrent
        {
            Id = 10,
            Name = "Rollback Torrent",
            SavePath = "/downloads/old",
        };

        this.torrentRepository.Get(10).Returns(torrent);
        this.downloadEngine.MoveTorrentFilesAsync(10, "/downloads/new", true)
            .Returns(Task.FromException(new IOException("Disk full")));

        var act = async () => await this.service.SetLocationAsync(10, "/downloads/new", moveFiles: true);
        await act.Should().ThrowAsync<IOException>().WithMessage("Disk full");

        await this.downloadEngine.Received(1).MoveTorrentFilesAsync(10, "/downloads/old", moveFiles: true);
        this.torrentRepository.DidNotReceive().Update(Arg.Any<Torrent>());
        torrent.SavePath.Should().Be("/downloads/old");
    }

    [Test]
    public async Task SetLocationAsync_WhenRepositoryUpdateThrows_RollsBackFilesToOldSavePathAndRethrows()
    {
        var torrent = new Torrent
        {
            Id = 11,
            Name = "Db Fail Torrent",
            SavePath = "/downloads/old",
        };

        this.torrentRepository.Get(11).Returns(torrent);
        this.torrentRepository.When(r => r.Update(Arg.Any<Torrent>()))
            .Do(_ => throw new InvalidOperationException("DB locked"));

        var act = async () => await this.service.SetLocationAsync(11, "/downloads/new", moveFiles: true);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("DB locked");

        await this.downloadEngine.Received(1).MoveTorrentFilesAsync(11, "/downloads/new", moveFiles: true);
        await this.downloadEngine.Received(1).MoveTorrentFilesAsync(11, "/downloads/old", moveFiles: true);
        torrent.SavePath.Should().Be("/downloads/old");
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentUpdatedEvent>());
    }

    [Test]
    public async Task SetLocationAsync_WhenEngineMoveAndRollbackBothThrow_ThrowsOriginalException()
    {
        var torrent = new Torrent
        {
            Id = 12,
            Name = "Double Fail Torrent",
            SavePath = "/downloads/old",
        };

        this.torrentRepository.Get(12).Returns(torrent);
        this.downloadEngine.MoveTorrentFilesAsync(12, "/downloads/new", true)
            .Returns(Task.FromException(new IOException("Original error")));
        this.downloadEngine.MoveTorrentFilesAsync(12, "/downloads/old", true)
            .Returns(Task.FromException(new IOException("Rollback error")));

        var act = async () => await this.service.SetLocationAsync(12, "/downloads/new", moveFiles: true);
        var ex = await act.Should().ThrowAsync<IOException>();
        ex.WithMessage("Original error");

        torrent.SavePath.Should().Be("/downloads/old");
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenAppFolderInfoProvided_SavesTorrentToAppDataFolder()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "leecharr_test_" + Guid.NewGuid().ToString("N"));
        try
        {
            var appFolderInfo = Substitute.For<NzbDrone.Common.EnvironmentInfo.IAppFolderInfo>();
            appFolderInfo.AppDataFolder.Returns(tempDir);

            var customService = new TorrentService(
                this.torrentRepository,
                this.fileRepository,
                this.categoryService,
                this.mediaEnrichmentService,
                this.configService,
                this.downloadEngine,
                this.eventAggregator,
                this.trackerEntryRepository,
                storagePathService: this.storagePathService,
                appFolderInfo: appFolderInfo);

            var parsed = new ParsedTorrent
            {
                InfoHash = "aabbccddeeff00112233445566778899aabbccdd",
                Name = "TestTorrent",
                TotalSize = 1000,
                Files = new List<ParsedTorrentFile> { new() { Path = "test.mkv", Size = 1000 } },
            };
            var rawBytes = new byte[] { 1, 2, 3, 4 };

            await customService.AddFromParsedTorrentAsync(parsed, "movies", "/downloads/movies", false, rawBytes);

            var expectedPath = Path.Combine(tempDir, "Torrents", "aabbccddeeff00112233445566778899aabbccdd.torrent");
            File.Exists(expectedPath).Should().BeTrue();
            (await File.ReadAllBytesAsync(expectedPath)).Should().Equal(rawBytes);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Test]
    public void Torrent_CumulativeSeedingTimeSeconds_Calculates_SeedTimeMinutes_And_SeedingTimeSeconds()
    {
        var torrent = new Torrent
        {
            CumulativeSeedingTimeSeconds = 3665,
            DateCompleted = DateTime.UtcNow.AddDays(-10),
        };

        torrent.SeedingTimeSeconds.Should().Be(3665);
        torrent.SeedTimeMinutes.Should().Be(61);
    }

    [Test]
    public async Task UpdateAsync_WhenRateLimitsChangeWithoutCategoryChange_InvokesSetTorrentRateLimitsAsyncOnDownloadEngine()
    {
        var existing = new Torrent
        {
            Id = 10,
            Category = "movies",
            DownloadLimit = 0,
            UploadLimit = 0,
        };
        this.torrentRepository.Get(10).Returns(existing);
        this.torrentRepository.Update(Arg.Any<Torrent>()).Returns(callInfo => callInfo.Arg<Torrent>());

        var updated = new Torrent
        {
            Id = 10,
            Category = "movies",
            DownloadLimit = 500,
            UploadLimit = 250,
        };

        await this.service.UpdateAsync(updated);

        await this.downloadEngine.Received(1).SetTorrentRateLimitsAsync(10, 500, 250);
        this.torrentRepository.Received(1).Update(updated);
    }

    [Test]
    public void Get_WhenTaskHasZeroSessionDownloaded_PreservesCompletedDownloadedAndCalculatesRatioFromTotalSize()
    {
        var torrent = new Torrent
        {
            Id = 5,
            Name = "Completed Torrent",
            TotalSize = 1000,
            Downloaded = 1000,
            Uploaded = 2000,
            Progress = 1.0,
            Status = TorrentStatus.Seeding,
        };
        this.torrentRepository.Get(5).Returns(torrent);

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.Progress.Returns(1.0);
        task.DownloadedBytes.Returns(0); // 0 session downloaded bytes after restart
        task.UploadedBytes.Returns(500); // 500 session uploaded bytes
        this.downloadEngine.GetTask(5).Returns(task);

        var result = this.service.Get(5);

        result.Downloaded.Should().Be(1000);
        result.Uploaded.Should().Be(2500); // Preserves cumulative lifetime uploaded: 2000 baseline + 500 session
        result.Ratio.Should().Be(2.5); // 2500 / 1000
    }

    [Test]
    public void Get_WhenLifetimeEngineUploadDiffersFromDatabase_UsesEngineTotalWithoutDoubleCount()
    {
        var torrent = new Torrent
        {
            Id = 51,
            Name = "Seeding Torrent",
            TotalSize = 1000,
            Downloaded = 1000,
            Uploaded = 400,
            Progress = 1.0,
            Status = TorrentStatus.Seeding,
        };
        this.torrentRepository.Get(51).Returns(torrent);

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.Progress.Returns(1.0);
        task.UploadedBytes.Returns(500);
        task.UploadedBytesIsLifetimeTotal.Returns(true);
        this.downloadEngine.GetTask(51).Returns(task);

        var result = this.service.Get(51);

        result.Uploaded.Should().Be(500);
        result.Ratio.Should().Be(0.5);
    }

    [Test]
    public void Get_WhenDownloading_CalculatesEtaFromRemainingProgressAndTotalSize()
    {
        var torrent = new Torrent
        {
            Id = 6,
            Name = "Downloading Torrent",
            TotalSize = 10000,
            Downloaded = 5000,
            Progress = 0.5,
            Status = TorrentStatus.Downloading,
        };
        this.torrentRepository.Get(6).Returns(torrent);

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Downloading);
        task.Progress.Returns(0.5);
        task.DownloadedBytes.Returns(100); // Only 100 bytes downloaded in this session
        task.DownloadSpeed.Returns(1000); // 1000 bytes/sec
        this.downloadEngine.GetTask(6).Returns(task);

        var result = this.service.Get(6);

        // Remaining bytes = 10000 - (10000 * 0.5) = 5000 bytes. ETA = 5000 / 1000 = 5 seconds.
        result.Eta.Should().Be(5);
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenTorrentAlreadyExists_ReturnsExistingTorrentWithoutInsertingOrPublishingEvent()
    {
        var existingTorrent = new Torrent
        {
            Id = 99,
            Name = "Existing Torrent",
            InfoHash = "1234567890abcdef1234567890abcdef12345678",
            Status = TorrentStatus.Seeding,
        };

        this.torrentRepository.GetByInfoHash("1234567890abcdef1234567890abcdef12345678").Returns(existingTorrent);

        var parsed = new ParsedTorrent
        {
            Name = "Duplicate Torrent",
            InfoHash = "1234567890abcdef1234567890abcdef12345678",
            PieceLength = 1024,
            TotalSize = 2048,
            Files = new List<ParsedTorrentFile> { new() { Path = "f.mkv", Size = 2048 } },
        };

        var result = await this.service.AddFromParsedTorrentAsync(parsed, "movies", "/downloads/movies", false, Array.Empty<byte>());

        result.Should().BeSameAs(existingTorrent);
        this.torrentRepository.DidNotReceive().Insert(Arg.Any<Torrent>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentAddedEvent>());
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenTorrentWithUppercaseInfoHashAlreadyExists_ReturnsExistingTorrent()
    {
        var existingTorrent = new Torrent
        {
            Id = 99,
            Name = "Existing Torrent",
            InfoHash = "1234567890abcdef1234567890abcdef12345678",
            Status = TorrentStatus.Seeding,
        };

        this.torrentRepository.GetByInfoHash("1234567890abcdef1234567890abcdef12345678").Returns(existingTorrent);

        var parsed = new ParsedTorrent
        {
            Name = "Duplicate Uppercase Torrent",
            InfoHash = "1234567890ABCDEF1234567890ABCDEF12345678",
            PieceLength = 1024,
            TotalSize = 2048,
            Files = new List<ParsedTorrentFile> { new() { Path = "f.mkv", Size = 2048 } },
        };

        var result = await this.service.AddFromParsedTorrentAsync(parsed, "movies", "/downloads/movies", false, Array.Empty<byte>());

        result.Should().BeSameAs(existingTorrent);
        this.torrentRepository.DidNotReceive().Insert(Arg.Any<Torrent>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentAddedEvent>());
    }

    [Test]
    public async Task AddFromMagnetAsync_WhenTorrentAlreadyExists_ReturnsExistingTorrentWithoutInsertingOrPublishingEvent()
    {
        var existingTorrent = new Torrent
        {
            Id = 88,
            Name = "Existing Magnet Torrent",
            InfoHash = "abcdef1234567890abcdef1234567890abcdef12",
            Status = TorrentStatus.Downloading,
        };

        this.torrentRepository.GetByInfoHash("abcdef1234567890abcdef1234567890abcdef12").Returns(existingTorrent);

        var magnetUri = "magnet:?xt=urn:btih:ABCDEF1234567890ABCDEF1234567890ABCDEF12&dn=DuplicateMagnet";

        var result = await this.service.AddFromMagnetAsync(magnetUri, "tv", "/downloads/tv", false);

        result.Should().BeSameAs(existingTorrent);
        this.torrentRepository.DidNotReceive().Insert(Arg.Any<Torrent>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentAddedEvent>());
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenEngineAddFails_RollsBackAndThrows()
    {
        var parsed = new ParsedTorrent
        {
            InfoHash = "1234567890abcdef1234567890abcdef12345678",
            Name = "FailedAdd",
            PieceLength = 16384,
            TotalSize = 100,
            AnnounceUrl = "http://tracker.example/announce",
            Files = new List<ParsedTorrentFile> { new() { Path = "a.txt", Size = 100 } },
        };

        this.downloadEngine
            .AddTorrentAsync(Arg.Any<Torrent>(), Arg.Any<byte[]>(), Arg.Any<string>())
            .Returns(Task.FromException<IDownloadTask>(new InvalidOperationException("add_torrent failed")));

        var act = async () => await this.service.AddFromParsedTorrentAsync(parsed, "movies", "/downloads/movies", false, new byte[] { 1 });

        await act.Should().ThrowAsync<InvalidOperationException>();
        this.torrentRepository.Received(1).Delete(1);
        this.fileRepository.Received(1).DeleteByTorrentId(1);
        this.trackerEntryRepository.Received(1).DeleteByTorrentId(1);
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentAddedEvent>());
    }

    [Test]
    public async Task AddFromMagnetAsync_WhenEngineAddFails_RollsBackAndThrows()
    {
        var magnetUri = "magnet:?xt=urn:btih:abcdef1234567890abcdef1234567890abcdef12&dn=FailedMagnet&tr=http%3A%2F%2Ftracker.example%2Fannounce";

        this.downloadEngine
            .AddTorrentAsync(Arg.Any<Torrent>(), Arg.Any<byte[]>(), Arg.Any<string>())
            .Returns(Task.FromException<IDownloadTask>(new InvalidOperationException("add_torrent failed")));

        var act = async () => await this.service.AddFromMagnetAsync(magnetUri, "tv", "/downloads/tv", false);

        await act.Should().ThrowAsync<InvalidOperationException>();
        this.torrentRepository.Received(1).Delete(1);
        this.trackerEntryRepository.Received(1).DeleteByTorrentId(1);
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentAddedEvent>());
    }

    [Test]
    public async Task ForceRecheckAsync_WhenTorrentExists_UpdatesStatusToCheckingAndPublishesEvent()
    {
        var torrent = new Torrent
        {
            Id = 99,
            Name = "Rechecking Torrent",
            Status = TorrentStatus.Downloading,
        };

        this.torrentRepository.Get(99).Returns(torrent);

        await this.service.ForceRecheckAsync(99);

        torrent.Status.Should().Be(TorrentStatus.Checking);
        this.torrentRepository.Received(1).Update(torrent);
        await this.downloadEngine.Received(1).ForceRecheckAsync(99);
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentStatusChangedEvent>(e =>
            e.Torrent.Id == 99 &&
            e.OldStatus == TorrentStatus.Downloading &&
            e.NewStatus == TorrentStatus.Checking));
    }

    [Test]
    public async Task ForceRecheckAsync_WhenTorrentNotFound_DoesNothing()
    {
        this.torrentRepository.Get(999).Returns((Torrent)null);

        await this.service.ForceRecheckAsync(999);

        this.torrentRepository.DidNotReceive().Update(Arg.Any<Torrent>());
        await this.downloadEngine.DidNotReceive().ForceRecheckAsync(Arg.Any<int>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentStatusChangedEvent>());
    }

    [Test]
    public async Task Handle_CategoryUpdatedEvent_PropagatesToAllTorrentsInCategory_RespectingExplicitOverrides()
    {
        var category = new Category
        {
            Id = 1,
            Name = "movies",
            DefaultDownloadLimit = 20000,
            DefaultUploadLimit = 5000,
        };

        var torrentInherited = new Torrent
        {
            Id = 1,
            Name = "Inherited Torrent",
            Category = "movies",
            DownloadLimit = 0,
            UploadLimit = 0,
        };

        var torrentOverride = new Torrent
        {
            Id = 2,
            Name = "Override Torrent",
            Category = "movies",
            DownloadLimit = 8000,
            UploadLimit = 3000,
        };

        this.torrentRepository.GetByCategory("movies").Returns(new List<Torrent> { torrentInherited, torrentOverride });
        this.speedSchedulerService.ResolveEffectiveDownloadLimit(0, 20000).Returns(20000);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(0, 5000).Returns(5000);
        this.speedSchedulerService.ResolveEffectiveDownloadLimit(8000, 20000).Returns(8000);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(3000, 5000).Returns(3000);

        this.service.Handle(new CategoryUpdatedEvent { Category = category });

        await this.downloadEngine.Received(1).SetTorrentRateLimitsAsync(1, 20000, 5000);
        await this.downloadEngine.Received(1).SetTorrentRateLimitsAsync(2, 8000, 3000);
        await this.downloadEngine.Received(1).SetTorrentCategoryAsync(1, "movies");
        await this.downloadEngine.Received(1).SetTorrentCategoryAsync(2, "movies");
    }

    [Test]
    public async Task Handle_CategoryDeletedEvent_PropagatesFallbackLimitsToAffectedTorrents()
    {
        var torrentInherited = new Torrent
        {
            Id = 1,
            Name = "Inherited Torrent",
            Category = string.Empty,
            DownloadLimit = 0,
            UploadLimit = 0,
        };

        var torrentOverride = new Torrent
        {
            Id = 2,
            Name = "Override Torrent",
            Category = string.Empty,
            DownloadLimit = 8000,
            UploadLimit = 3000,
        };

        this.torrentRepository.Get(1).Returns(torrentInherited);
        this.torrentRepository.Get(2).Returns(torrentOverride);

        this.speedSchedulerService.ResolveEffectiveDownloadLimit(0, 0).Returns(0);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(0, 0).Returns(0);
        this.speedSchedulerService.ResolveEffectiveDownloadLimit(8000, 0).Returns(8000);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(3000, 0).Returns(3000);

        this.service.Handle(new CategoryDeletedEvent
        {
            CategoryId = 1,
            CategoryName = "movies",
            AffectedTorrentIds = new List<int> { 1, 2 },
        });

        await this.downloadEngine.Received(1).SetTorrentRateLimitsAsync(1, 0, 0);
        await this.downloadEngine.Received(1).SetTorrentRateLimitsAsync(2, 8000, 3000);
        await this.downloadEngine.Received(1).SetTorrentCategoryAsync(1, string.Empty);
        await this.downloadEngine.Received(1).SetTorrentCategoryAsync(2, string.Empty);
    }

    [Test]
    public async Task SetCategoryAsync_ResolvesEffectiveLimitsAndAppliesToDownloadEngine()
    {
        var torrent = new Torrent
        {
            Id = 10,
            Name = "Test Torrent",
            Category = string.Empty,
            DownloadLimit = 0,
            UploadLimit = 0,
        };

        var category = new Category
        {
            Id = 5,
            Name = "tv",
            DefaultDownloadLimit = 15000,
            DefaultUploadLimit = 4000,
            TargetRatio = 2.0,
            TargetSeedTimeMinutes = 120,
        };

        this.torrentRepository.Get(10).Returns(torrent);
        this.categoryService.GetByName("tv").Returns(category);
        this.speedSchedulerService.ResolveEffectiveDownloadLimit(0, 15000).Returns(15000);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(0, 4000).Returns(4000);

        await this.service.SetCategoryAsync(10, "tv");

        torrent.Category.Should().Be("tv");
        torrent.DownloadLimit.Should().Be(0); // Preserved as 0 (no override)
        torrent.UploadLimit.Should().Be(0);
        torrent.TargetRatio.Should().Be(0);
        torrent.TargetSeedTimeMinutes.Should().Be(0);
        this.service.GetEffectiveTargetRatio(torrent).Should().Be(2.0);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrent).Should().Be(120);

        await this.downloadEngine.Received(1).SetTorrentRateLimitsAsync(10, 15000, 4000);
        await this.downloadEngine.Received(1).SetTorrentCategoryAsync(10, "tv");
        this.torrentRepository.Received(1).Update(torrent);
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenCategoryHasDefaultLimit_AppliesEffectiveLimitToEngineWithoutHardcodingEntityOverride()
    {
        var category = new Category
        {
            Id = 1,
            Name = "movies",
            DefaultDownloadLimit = 12000,
            DefaultUploadLimit = 6000,
            TargetRatio = 1.5,
            TargetSeedTimeMinutes = 60,
        };

        this.categoryService.GetByName("movies").Returns(category);
        this.speedSchedulerService.ResolveEffectiveDownloadLimit(0, 12000).Returns(12000);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(0, 6000).Returns(6000);

        var parsed = new ParsedTorrent
        {
            InfoHash = "1122334455667788990011223344556677889900",
            Name = "NewMovie",
            PieceLength = 1000,
            TotalSize = 1000,
            Files = new List<ParsedTorrentFile> { new() { Path = "movie.mkv", Size = 1000 } },
        };

        var result = await this.service.AddFromParsedTorrentAsync(parsed, "movies", "/downloads/movies", false);

        result.Category.Should().Be("movies");
        result.DownloadLimit.Should().Be(0); // Remains 0 for dynamic inheritance
        result.UploadLimit.Should().Be(0);
        result.TargetRatio.Should().Be(0);
        result.TargetSeedTimeMinutes.Should().Be(0);
        this.service.GetEffectiveTargetRatio(result).Should().Be(1.5);
        this.service.GetEffectiveTargetSeedTimeMinutes(result).Should().Be(60);

        await this.downloadEngine.Received(1).SetTorrentRateLimitsAsync(result.Id, 12000, 6000);
    }

    [Test]
    public void GetEffectiveLimits_WhenTagPoliciesSet_AppliesBetweenTorrentAndCategory()
    {
        var category = new Category
        {
            Id = 1,
            Name = "tv",
            DefaultDownloadLimit = 25000,
            DefaultUploadLimit = 10000,
            TargetRatio = 1.0,
            TargetSeedTimeMinutes = 30,
        };
        this.categoryService.GetByName("tv").Returns(category);
        this.configService.GlobalSeedRatioLimit.Returns(0.5);

        var tag = new Tag
        {
            Id = 9,
            Label = "strict",
            DownloadLimitKbps = 4000,
            UploadLimitKbps = 2000,
            MinSeedRatio = 2.5,
            MinSeedTimeSeconds = 600,
        };
        this.tagRepository.Get(9).Returns(tag);

        var torrent = new Torrent
        {
            Id = 1,
            Category = "tv",
            TagIds = new List<int> { 9 },
            DownloadLimit = 0,
            UploadLimit = 0,
            TargetRatio = 0,
            TargetSeedTimeMinutes = 0,
        };

        this.speedSchedulerService.ResolveEffectiveDownloadLimit(4000, 25000).Returns(4000);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(2000, 10000).Returns(2000);

        this.service.GetEffectiveDownloadLimit(torrent).Should().Be(4000);
        this.service.GetEffectiveUploadLimit(torrent).Should().Be(2000);
        this.service.GetEffectiveTargetRatio(torrent).Should().Be(2.5);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrent).Should().Be(10);
    }

    [Test]
    public void GetEffectiveDownloadLimit_And_GetEffectiveUploadLimit_FollowsHierarchy()
    {
        var category = new Category
        {
            Id = 1,
            Name = "tv",
            DefaultDownloadLimit = 25000,
            DefaultUploadLimit = 10000,
        };
        this.categoryService.GetByName("tv").Returns(category);

        var torrentInherited = new Torrent
        {
            Id = 1,
            Category = "tv",
            DownloadLimit = 0,
            UploadLimit = 0,
        };

        var torrentOverride = new Torrent
        {
            Id = 2,
            Category = "tv",
            DownloadLimit = 7500,
            UploadLimit = 2500,
        };

        this.speedSchedulerService.ResolveEffectiveDownloadLimit(0, 25000).Returns(25000);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(0, 10000).Returns(10000);
        this.speedSchedulerService.ResolveEffectiveDownloadLimit(7500, 25000).Returns(7500);
        this.speedSchedulerService.ResolveEffectiveUploadLimit(2500, 10000).Returns(2500);

        this.service.GetEffectiveDownloadLimit(torrentInherited).Should().Be(25000);
        this.service.GetEffectiveUploadLimit(torrentInherited).Should().Be(10000);

        this.service.GetEffectiveDownloadLimit(torrentOverride).Should().Be(7500);
        this.service.GetEffectiveUploadLimit(torrentOverride).Should().Be(2500);
    }

    [Test]
    public void GetEffectiveTargetRatio_And_GetEffectiveTargetSeedTimeMinutes_FollowsHierarchy()
    {
        var category = new Category
        {
            Id = 1,
            Name = "tv",
            TargetRatio = 2.5,
            TargetSeedTimeMinutes = 180,
        };
        this.categoryService.GetByName("tv").Returns(category);
        this.configService.GlobalSeedRatioLimit.Returns(1.2);

        var torrentInherited = new Torrent
        {
            Id = 1,
            Category = "tv",
            TargetRatio = 0,
            TargetSeedTimeMinutes = 0,
        };

        var torrentOverride = new Torrent
        {
            Id = 2,
            Category = "tv",
            TargetRatio = 3.0,
            TargetSeedTimeMinutes = 240,
        };

        var torrentNoCategory = new Torrent
        {
            Id = 3,
            Category = string.Empty,
            TargetRatio = 0,
            TargetSeedTimeMinutes = 0,
        };

        this.service.GetEffectiveTargetRatio(torrentInherited).Should().Be(2.5);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrentInherited).Should().Be(180);

        this.service.GetEffectiveTargetRatio(torrentOverride).Should().Be(3.0);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrentOverride).Should().Be(240);

        this.service.GetEffectiveTargetRatio(torrentNoCategory).Should().Be(1.2);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrentNoCategory).Should().Be(TorrentShareLimits.ApiNoMinuteLimit);
    }

    [Test]
    public void GetEffectiveTargetRatio_WhenTorrentUnlimited_DoesNotInheritCategoryOrGlobal()
    {
        var category = new Category
        {
            Id = 1,
            Name = "tv",
            TargetRatio = 2.5,
        };
        this.categoryService.GetByName("tv").Returns(category);
        this.configService.GlobalSeedRatioLimit.Returns(1.2);

        var torrent = new Torrent
        {
            Id = 4,
            Category = "tv",
            TargetRatioLimitKind = TorrentShareLimitKind.Unlimited,
        };

        this.service.GetEffectiveTargetRatio(torrent).Should().Be(TorrentShareLimits.ApiNoRatioLimit);
    }

    [Test]
    public void CategoryLimits_WhenCategoryUpdated_DynamicallyAffectsExistingTorrents()
    {
        var category = new Category
        {
            Id = 2,
            Name = "anime",
            TargetRatio = 2.0,
            TargetSeedTimeMinutes = 120,
        };
        this.categoryService.GetByName("anime").Returns(category);

        var torrent = new Torrent
        {
            Id = 50,
            Name = "Anime Episode 1",
            Category = "anime",
            TargetRatio = 0,
            TargetSeedTimeMinutes = 0,
        };

        this.service.GetEffectiveTargetRatio(torrent).Should().Be(2.0);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrent).Should().Be(120);

        // User updates category target limits
        category.TargetRatio = 4.0;
        category.TargetSeedTimeMinutes = 300;

        // Existing torrent without override dynamically reflects new limits
        this.service.GetEffectiveTargetRatio(torrent).Should().Be(4.0);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrent).Should().Be(300);
    }

    [Test]
    public async Task AddFromMagnetAsync_WhenCategoryHasLimits_LeavesEntityLimitsZeroForDynamicInheritance()
    {
        var category = new Category
        {
            Id = 3,
            Name = "music",
            TargetRatio = 1.8,
            TargetSeedTimeMinutes = 90,
        };
        this.categoryService.GetByName("music").Returns(category);

        var magnet = "magnet:?xt=urn:btih:3344556677889900112233445566778899001122&dn=Album";
        var result = await this.service.AddFromMagnetAsync(magnet, "music", "/downloads/music", false);

        result.Category.Should().Be("music");
        result.TargetRatio.Should().Be(0);
        result.TargetSeedTimeMinutes.Should().Be(0);
        this.service.GetEffectiveTargetRatio(result).Should().Be(1.8);
        this.service.GetEffectiveTargetSeedTimeMinutes(result).Should().Be(90);
    }

    [Test]
    public async Task SetCategoryAsync_WhenChangingCategory_DynamicallyReflectsNewCategoryLimits()
    {
        var cat1 = new Category { Id = 1, Name = "cat1", TargetRatio = 1.5, TargetSeedTimeMinutes = 60 };
        var cat2 = new Category { Id = 2, Name = "cat2", TargetRatio = 3.0, TargetSeedTimeMinutes = 180 };
        this.categoryService.GetByName("cat1").Returns(cat1);
        this.categoryService.GetByName("cat2").Returns(cat2);

        var torrent = new Torrent
        {
            Id = 77,
            Name = "Moving Torrent",
            Category = "cat1",
            TargetRatio = 0,
            TargetSeedTimeMinutes = 0,
        };
        this.torrentRepository.Get(77).Returns(torrent);

        this.service.GetEffectiveTargetRatio(torrent).Should().Be(1.5);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrent).Should().Be(60);

        // Move to cat2
        await this.service.SetCategoryAsync(77, "cat2");

        torrent.Category.Should().Be("cat2");
        torrent.TargetRatio.Should().Be(0);
        torrent.TargetSeedTimeMinutes.Should().Be(0);
        this.service.GetEffectiveTargetRatio(torrent).Should().Be(3.0);
        this.service.GetEffectiveTargetSeedTimeMinutes(torrent).Should().Be(180);
    }

    [Test]
    public async Task UpdateAsync_WhenCategoryChanges_DoesNotFreezeCategoryLimitsIntoTorrent()
    {
        var cat = new Category { Id = 1, Name = "books", TargetRatio = 2.0, TargetSeedTimeMinutes = 100 };
        this.categoryService.GetByName("books").Returns(cat);

        var existing = new Torrent
        {
            Id = 88,
            Name = "Old Book",
            Category = string.Empty,
            TargetRatio = 0,
            TargetSeedTimeMinutes = 0,
        };
        this.torrentRepository.Get(88).Returns(existing);

        var updatedInput = new Torrent
        {
            Id = 88,
            Name = "Old Book",
            Category = "books",
            TargetRatio = 0,
            TargetSeedTimeMinutes = 0,
        };

        this.torrentRepository.Update(Arg.Any<Torrent>()).Returns(callInfo => callInfo.Arg<Torrent>());

        var result = await this.service.UpdateAsync(updatedInput);

        result.Category.Should().Be("books");
        result.TargetRatio.Should().Be(0);
        result.TargetSeedTimeMinutes.Should().Be(0);
        this.service.GetEffectiveTargetRatio(result).Should().Be(2.0);
        this.service.GetEffectiveTargetSeedTimeMinutes(result).Should().Be(100);
        await this.downloadEngine.Received(1).SetTorrentCategoryAsync(88, "books");
    }

    [Test]
    public void Get_WhenZeroDownloadedAndZeroTotalSize_CalculatesZeroRatioWithoutDivisionByZero()
    {
        var torrent = new Torrent
        {
            Id = 701,
            Name = "Zero Size Torrent",
            TotalSize = 0,
            Downloaded = 0,
            Uploaded = 1000,
            Progress = 0.0,
            Status = TorrentStatus.Downloading,
        };
        this.torrentRepository.Get(701).Returns(torrent);

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Downloading);
        task.Progress.Returns(0.0);
        task.DownloadedBytes.Returns(0);
        task.UploadedBytes.Returns(1000);
        this.downloadEngine.GetTask(701).Returns(task);

        var result = this.service.Get(701);

        result.Ratio.Should().Be(0.0);
        double.IsNaN(result.Ratio).Should().BeFalse();
        double.IsInfinity(result.Ratio).Should().BeFalse();
    }

    [Test]
    public void Get_WhenZeroSizeAndZeroUploaded_CalculatesZeroRatioWithoutDivisionByZero()
    {
        var torrent = new Torrent
        {
            Id = 702,
            Name = "Zero Size Zero Uploaded Torrent",
            TotalSize = 0,
            Downloaded = 0,
            Uploaded = 0,
            Progress = 0.0,
            Status = TorrentStatus.Downloading,
        };
        this.torrentRepository.Get(702).Returns(torrent);

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Downloading);
        task.Progress.Returns(0.0);
        task.DownloadedBytes.Returns(0);
        task.UploadedBytes.Returns(0);
        this.downloadEngine.GetTask(702).Returns(task);

        var result = this.service.Get(702);

        result.Ratio.Should().Be(0.0);
        double.IsNaN(result.Ratio).Should().BeFalse();
        double.IsInfinity(result.Ratio).Should().BeFalse();
    }

    [Test]
    public void Get_WhenZeroDownloadedWithPositiveTotalSizeAndZeroUploaded_CalculatesZeroRatio()
    {
        var torrent = new Torrent
        {
            Id = 703,
            Name = "Zero Uploaded Torrent",
            TotalSize = 5000,
            Downloaded = 0,
            Uploaded = 0,
            Progress = 0.0,
            Status = TorrentStatus.Downloading,
        };
        this.torrentRepository.Get(703).Returns(torrent);

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Downloading);
        task.Progress.Returns(0.0);
        task.DownloadedBytes.Returns(0);
        task.UploadedBytes.Returns(0);
        this.downloadEngine.GetTask(703).Returns(task);

        var result = this.service.Get(703);

        result.Ratio.Should().Be(0.0);
    }

    [Test]
    public async Task MoveQueueAsync_UpdatesQueuePositionsViaBatchUpdateMany_AndPublishesUpdatedEvents()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };

        this.torrentRepository.Get(3).Returns(t3);
        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3 });

        await this.service.MoveQueueAsync(3, "top");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 3 &&
            torrents.ElementAt(0).Id == 3 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 1 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 2 && torrents.ElementAt(2).QueuePosition == 3));

        this.eventAggregator.Received(3).PublishEvent(Arg.Any<TorrentUpdatedEvent>());
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e => e.Torrent.Id == 3 && e.Torrent.QueuePosition == 1));
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e => e.Torrent.Id == 1 && e.Torrent.QueuePosition == 2));
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e => e.Torrent.Id == 2 && e.Torrent.QueuePosition == 3));
    }

    [Test]
    public async Task MoveQueueAsync_NonExistentTorrent_DoesNotUpdateOrPublish()
    {
        this.torrentRepository.Get(999).Returns((Torrent)null!);

        await this.service.MoveQueueAsync(999, "top");

        this.torrentRepository.DidNotReceive().UpdateMany(Arg.Any<IEnumerable<Torrent>>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentUpdatedEvent>());
    }

    [Test]
    public async Task MoveQueueAsync_ReordersUpAndDownPositions()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };

        this.torrentRepository.Get(2).Returns(t2);
        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3 });

        await this.service.MoveQueueAsync(2, "up");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 3 &&
            torrents.ElementAt(0).Id == 2 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 1 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 3 && torrents.ElementAt(2).QueuePosition == 3));
    }

    [Test]
    public async Task MoveQueueAsync_WithNumericIndex_InsertsAtTargetIndexAndReindexes()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };
        var t4 = new Torrent { Id = 4, Name = "T4", QueuePosition = 4 };

        this.torrentRepository.Get(1).Returns(t1);
        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3, t4 });

        await this.service.MoveQueueAsync(1, "2");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 4 &&
            torrents.ElementAt(0).Id == 2 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 3 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 1 && torrents.ElementAt(2).QueuePosition == 3 &&
            torrents.ElementAt(3).Id == 4 && torrents.ElementAt(3).QueuePosition == 4));
    }

    [Test]
    public async Task MoveQueueAsync_WithOutOfBoundsNumericIndex_ClampsIndex()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };

        this.torrentRepository.Get(3).Returns(t3);
        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3 });

        await this.service.MoveQueueAsync(3, "-10");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 3 &&
            torrents.ElementAt(0).Id == 3 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 1 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 2 && torrents.ElementAt(2).QueuePosition == 3));
    }

    [Test]
    public async Task MoveQueueBatchAsync_MoveUp_AtTopBoundary_LocksBoundaryAndPreventsLeapfrogging()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };

        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3 });

        await this.service.MoveQueueBatchAsync(new[] { 1, 2 }, "up");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 3 &&
            torrents.ElementAt(0).Id == 1 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 2 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 3 && torrents.ElementAt(2).QueuePosition == 3));
    }

    [Test]
    public async Task MoveQueueBatchAsync_MoveUp_NonBoundary_MovesTogetherPreservingOrder()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };
        var t4 = new Torrent { Id = 4, Name = "T4", QueuePosition = 4 };

        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3, t4 });

        await this.service.MoveQueueBatchAsync(new[] { 2, 3 }, "up");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 4 &&
            torrents.ElementAt(0).Id == 2 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 3 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 1 && torrents.ElementAt(2).QueuePosition == 3 &&
            torrents.ElementAt(3).Id == 4 && torrents.ElementAt(3).QueuePosition == 4));
    }

    [Test]
    public async Task MoveQueueBatchAsync_MoveDown_AtBottomBoundary_LocksBoundaryAndPreventsLeapfrogging()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };

        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3 });

        await this.service.MoveQueueBatchAsync(new[] { 2, 3 }, "down");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 3 &&
            torrents.ElementAt(0).Id == 1 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 2 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 3 && torrents.ElementAt(2).QueuePosition == 3));
    }

    [Test]
    public async Task MoveQueueBatchAsync_MoveDown_NonBoundary_MovesTogetherPreservingOrder()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };
        var t4 = new Torrent { Id = 4, Name = "T4", QueuePosition = 4 };

        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3, t4 });

        await this.service.MoveQueueBatchAsync(new[] { 2, 3 }, "down");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 4 &&
            torrents.ElementAt(0).Id == 1 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 4 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 2 && torrents.ElementAt(2).QueuePosition == 3 &&
            torrents.ElementAt(3).Id == 3 && torrents.ElementAt(3).QueuePosition == 4));
    }

    [Test]
    public async Task MoveQueueBatchAsync_MoveUp_WithOutOfOrderIds_ProcessesInAscendingQueueOrder()
    {
        var t1 = new Torrent { Id = 1, Name = "T1", QueuePosition = 1 };
        var t2 = new Torrent { Id = 2, Name = "T2", QueuePosition = 2 };
        var t3 = new Torrent { Id = 3, Name = "T3", QueuePosition = 3 };
        var t4 = new Torrent { Id = 4, Name = "T4", QueuePosition = 4 };

        this.torrentRepository.All().Returns(new List<Torrent> { t1, t2, t3, t4 });

        // Pass out of order: 3 then 2
        await this.service.MoveQueueBatchAsync(new[] { 3, 2 }, "up");

        this.torrentRepository.Received(1).UpdateMany(Arg.Is<IEnumerable<Torrent>>(torrents =>
            torrents != null &&
            torrents.Count() == 4 &&
            torrents.ElementAt(0).Id == 2 && torrents.ElementAt(0).QueuePosition == 1 &&
            torrents.ElementAt(1).Id == 3 && torrents.ElementAt(1).QueuePosition == 2 &&
            torrents.ElementAt(2).Id == 1 && torrents.ElementAt(2).QueuePosition == 3 &&
            torrents.ElementAt(3).Id == 4 && torrents.ElementAt(3).QueuePosition == 4));
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WithConfiguredAnnounceInterval_SetsTrackerAnnounceInterval()
    {
        this.configService.AnnounceIntervalSeconds.Returns(900);

        var parsed = new ParsedTorrent
        {
            InfoHash = "abcdef1234567890abcdef1234567890abcdef12",
            Name = "TrackerIntervalTorrent",
            PieceLength = 16384,
            TotalSize = 16384,
            AnnounceUrl = "http://tracker.example.com/announce",
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            var t = callInfo.Arg<Torrent>();
            t.Id = 99;
            t.DateAdded = DateTime.UtcNow;
            return t;
        });

        await this.service.AddFromParsedTorrentAsync(parsed);

        this.trackerEntryRepository.Received(1).Insert(Arg.Is<TrackerEntry>(entry =>
            entry.TorrentId == 99 &&
            entry.AnnounceInterval == 900 &&
            entry.Url == "http://tracker.example.com/announce"));
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WithDuplicateAnnounceListUrls_InsertsDistinctTrackerEntries()
    {
        var parsed = new ParsedTorrent
        {
            InfoHash = "abcdef1234567890abcdef1234567890abcdef13",
            Name = "DupAnnounceTorrent",
            PieceLength = 16384,
            TotalSize = 16384,
            AnnounceList = new List<List<string>>
            {
                new List<string> { "http://tracker.example.com/announce", "http://tracker.example.com/announce" },
                new List<string> { "HTTP://TRACKER.EXAMPLE.COM/announce" },
            },
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            var t = callInfo.Arg<Torrent>();
            t.Id = 100;
            t.DateAdded = DateTime.UtcNow;
            return t;
        });

        await this.service.AddFromParsedTorrentAsync(parsed);

        this.trackerEntryRepository.Received(1).InsertMany(Arg.Is<List<TrackerEntry>>(entries =>
            entries.Count == 1 &&
            entries[0].Url == "http://tracker.example.com/announce" &&
            entries[0].Tier == 0));
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_UsesStoragePathServiceForEffectiveSavePath()
    {
        this.storagePathService.GetCompletedDirectory("movies").Returns("/storage/pool/movies");

        var parsed = new ParsedTorrent
        {
            InfoHash = "fedcba0987654321fedcba0987654321fedcba09",
            Name = "StoragePathTorrent",
            PieceLength = 16384,
            TotalSize = 16384,
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 101;
            return insertedTorrent;
        });

        await this.service.AddFromParsedTorrentAsync(parsed, category: "movies");

        insertedTorrent.Should().NotBeNull();
        insertedTorrent.SavePath.Should().Be("/storage/pool/movies");
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenRootedSavePathOutsideAllowList_FallsBackToDefaultDownloadDir()
    {
        var defaultDir = "/downloads/completed";
        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns(defaultDir);

        var parsed = new ParsedTorrent
        {
            InfoHash = "abcdefabcdefabcdefabcdefabcdefabcdefabcd",
            Name = "OutsidePathTorrent",
            PieceLength = 16384,
            TotalSize = 16384,
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 102;
            return insertedTorrent;
        });

        await this.service.AddFromParsedTorrentAsync(parsed, category: "movies", savePath: "/tmp/outside");

        insertedTorrent.Should().NotBeNull();
        insertedTorrent.SavePath.Should().Be(defaultDir);
    }

    [Test]
    public async Task AddFromMagnetAsync_WhenRootedSavePathOutsideAllowList_FallsBackToDefaultDownloadDir()
    {
        var defaultDir = "/downloads/completed";
        this.storagePathService.GetCompletedDirectory(Arg.Any<string>()).Returns(defaultDir);

        var infoHash = "3333333333333333333333333333333333333333";
        var magnetUri = $"magnet:?xt=urn:btih:{infoHash}&dn=OutsideMagnet";
        this.torrentRepository.GetByInfoHash(infoHash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 103;
            return insertedTorrent;
        });

        await this.service.AddFromMagnetAsync(magnetUri, category: "movies", savePath: "/home/user/outside");

        insertedTorrent.Should().NotBeNull();
        insertedTorrent.SavePath.Should().Be(defaultDir);
    }

    [Test]
    public void Handle_TorrentDownloadCompletedEvent_WhenCategoryAutoStopFalse_SetsStatusToSeeding()
    {
        var torrent = new Torrent
        {
            Id = 50,
            Name = "SeedingTorrent",
            Category = "linux",
            Status = TorrentStatus.Downloading,
        };

        this.torrentRepository.Get(50).Returns(torrent);
        this.categoryService.GetByName("linux").Returns(new Category { Id = 1, Name = "linux", AutoStop = false });

        this.service.Handle(new TorrentDownloadCompletedEvent(new Torrent { Id = 50, SavePath = "/downloads/completed" }));

        torrent.Status.Should().Be(TorrentStatus.Seeding);
        torrent.Progress.Should().Be(1.0);
        torrent.SavePath.Should().Be("/downloads/completed");
        this.torrentRepository.Received(1).Update(torrent);
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentStatusChangedEvent>(e =>
            e.Torrent.Id == 50 && e.OldStatus == TorrentStatus.Downloading && e.NewStatus == TorrentStatus.Seeding));
    }

    [Test]
    public void Handle_TorrentDownloadCompletedEvent_WhenCategoryAutoStopTrue_SetsStatusToPausedAndPausesEngine()
    {
        var torrent = new Torrent
        {
            Id = 51,
            Name = "AutoStopTorrent",
            Category = "oneshot",
            Status = TorrentStatus.Downloading,
        };

        this.torrentRepository.Get(51).Returns(torrent);
        this.categoryService.GetByName("oneshot").Returns(new Category { Id = 2, Name = "oneshot", AutoStop = true });

        this.service.Handle(new TorrentDownloadCompletedEvent(new Torrent { Id = 51, SavePath = "/downloads/oneshot" }));

        torrent.Status.Should().Be(TorrentStatus.Paused);
        torrent.Progress.Should().Be(1.0);
        torrent.SavePath.Should().Be("/downloads/oneshot");
        this.torrentRepository.Received(1).Update(torrent);
        this.downloadEngine.Received(1).PauseTorrentAsync(51);
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentStatusChangedEvent>(e =>
            e.Torrent.Id == 51 && e.OldStatus == TorrentStatus.Downloading && e.NewStatus == TorrentStatus.Paused));
    }

    [Test]
    public void Handle_TorrentDownloadCompletedEvent_WhenTorrentDeletedConcurrentlyBeforeUpdate_DoesNotUpdateOrPublishStatusChanged()
    {
        var torrent = new Torrent
        {
            Id = 50,
            Name = "DeletedTorrent",
            Category = "linux",
            Status = TorrentStatus.Downloading,
        };

        this.torrentRepository.Get(50).Returns(torrent, (Torrent)null);
        this.categoryService.GetByName("linux").Returns(new Category { Id = 1, Name = "linux", AutoStop = false });

        this.service.Handle(new TorrentDownloadCompletedEvent(new Torrent { Id = 50, SavePath = "/downloads/completed" }));

        this.torrentRepository.DidNotReceive().Update(Arg.Any<Torrent>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentStatusChangedEvent>());
    }

    [Test]
    public void Handle_TorrentDownloadCompletedEvent_WhenTorrentDoesNotExistInRepository_DoesNotUpdateOrPublishStatusChanged()
    {
        this.torrentRepository.Get(52).Returns((Torrent)null);

        this.service.Handle(new TorrentDownloadCompletedEvent(new Torrent { Id = 52, SavePath = "/downloads/completed" }));

        this.torrentRepository.DidNotReceive().Update(Arg.Any<Torrent>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentStatusChangedEvent>());
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenConcurrentAdditionsOccur_SerializesQueuePositionAllocationAndInsertion()
    {
        var currentPosition = 0;
        var inCriticalSection = 0;
        var maxConcurrentInCriticalSection = 0;

        this.torrentRepository.GetNextQueuePosition().Returns(_ =>
        {
            var concurrent = Interlocked.Increment(ref inCriticalSection);
            int initialMax;
            do
            {
                initialMax = maxConcurrentInCriticalSection;
                if (concurrent <= initialMax)
                {
                    break;
                }
            }
            while (Interlocked.CompareExchange(ref maxConcurrentInCriticalSection, concurrent, initialMax) != initialMax);

            return Interlocked.Increment(ref currentPosition);
        });

        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            var t = callInfo.Arg<Torrent>();
            Interlocked.Decrement(ref inCriticalSection);
            return t;
        });

        var tasks = Enumerable.Range(1, 20).Select(i =>
        {
            var parsed = new ParsedTorrent
            {
                Name = $"Torrent {i}",
                InfoHash = $"{i:D40}",
            };
            return this.service.AddFromParsedTorrentAsync(parsed);
        }).ToArray();

        var results = await Task.WhenAll(tasks);

        maxConcurrentInCriticalSection.Should().Be(1);
        results.Select(t => t.QueuePosition).OrderBy(p => p).Should().Equal(Enumerable.Range(1, 20));
    }

    [Test]
    public async Task AddFromMagnetAsync_WhenConcurrentAdditionsOccur_SerializesQueuePositionAllocationAndInsertion()
    {
        var currentPosition = 0;
        var inCriticalSection = 0;
        var maxConcurrentInCriticalSection = 0;

        this.torrentRepository.GetNextQueuePosition().Returns(_ =>
        {
            var concurrent = Interlocked.Increment(ref inCriticalSection);
            int initialMax;
            do
            {
                initialMax = maxConcurrentInCriticalSection;
                if (concurrent <= initialMax)
                {
                    break;
                }
            }
            while (Interlocked.CompareExchange(ref maxConcurrentInCriticalSection, concurrent, initialMax) != initialMax);

            return Interlocked.Increment(ref currentPosition);
        });

        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            var t = callInfo.Arg<Torrent>();
            Interlocked.Decrement(ref inCriticalSection);
            return t;
        });

        var tasks = Enumerable.Range(1, 20).Select(i =>
        {
            var magnet = $"magnet:?xt=urn:btih:{i:D40}&dn=Torrent{i}";
            return this.service.AddFromMagnetAsync(magnet);
        }).ToArray();

        var results = await Task.WhenAll(tasks);

        maxConcurrentInCriticalSection.Should().Be(1);
        results.Select(t => t.QueuePosition).OrderBy(p => p).Should().Equal(Enumerable.Range(1, 20));
    }

    [Test]
    public void SyncWithEngine_SynchronizesInitialSeeding_FromTaskIsSuperSeeding()
    {
        var torrent = new Torrent
        {
            Id = 501,
            Name = "SuperSeeding Torrent",
            Status = TorrentStatus.Seeding,
            InitialSeeding = true,
            QueuePosition = 1,
            DateCompleted = DateTime.UtcNow,
        };

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.IsSuperSeeding.Returns(false);

        this.torrentRepository.Get(501).Returns(torrent);
        this.downloadEngine.GetTask(501).Returns(task);

        var result = this.service.Get(501);

        result.Should().NotBeNull();
        result.InitialSeeding.Should().BeFalse();
        this.torrentRepository.Received(1).Update(Arg.Is<Torrent>(t => t.Id == 501 && !t.InitialSeeding));
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e => e.Torrent.Id == 501 && !e.Torrent.InitialSeeding));
    }

    [Test]
    public void SyncWithEngine_WhenSuperSeedingConcludedOnActiveSeeder_UpdatesInitialSeedingPersistsAndPublishesTorrentUpdatedEvent()
    {
        var torrent = new Torrent
        {
            Id = 502,
            Name = "SuperSeeding Concluded Torrent",
            Status = TorrentStatus.Seeding,
            InitialSeeding = true,
            QueuePosition = 2,
            DateCompleted = DateTime.UtcNow,
        };

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.IsSuperSeeding.Returns(false);

        this.torrentRepository.Get(502).Returns(torrent);
        this.downloadEngine.GetTask(502).Returns(task);

        var result = this.service.Get(502);

        result.Should().NotBeNull();
        result.InitialSeeding.Should().BeFalse();
        this.torrentRepository.Received(1).Update(Arg.Is<Torrent>(t => t.Id == 502 && !t.InitialSeeding));
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e => e.Torrent.Id == 502 && !e.Torrent.InitialSeeding));
    }

    [Test]
    public void SyncWithEngine_WhenSuperSeedingDoesNotConclude_DoesNotPublishTorrentUpdatedEvent()
    {
        var torrent = new Torrent
        {
            Id = 503,
            Name = "Normal Seeding Torrent",
            Status = TorrentStatus.Seeding,
            InitialSeeding = false,
            QueuePosition = 3,
            DateCompleted = DateTime.UtcNow,
        };

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.IsSuperSeeding.Returns(false);

        this.torrentRepository.Get(503).Returns(torrent);
        this.downloadEngine.GetTask(503).Returns(task);

        var result = this.service.Get(503);

        result.Should().NotBeNull();
        result.InitialSeeding.Should().BeFalse();
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentUpdatedEvent>());
    }

    [TestCase("/etc")]
    [TestCase("/var/log")]
    [TestCase("/root")]
    [TestCase("C:\\Windows")]
    public async Task AddFromParsedTorrentAsync_WhenSavePathIsUnauthorizedHostDirectory_FallsBackToDefaultDownloadDir(string unauthorizedPath)
    {
        var parsed = new ParsedTorrent
        {
            InfoHash = "1111222233334444555566667777888899990000",
            Name = "HostDirectoryEscapeAttempt",
            PieceLength = 16384,
            TotalSize = 16384,
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 201;
            return insertedTorrent;
        });

        await this.service.AddFromParsedTorrentAsync(parsed, category: "movies", savePath: unauthorizedPath);

        insertedTorrent.Should().NotBeNull();
        insertedTorrent.SavePath.Should().Be("/downloads");
    }

    [TestCase("../../../etc/passwd")]
    [TestCase("..\\..\\Windows")]
    public async Task AddFromParsedTorrentAsync_WhenSavePathTraversesOutsideAllowedRoots_FallsBackToDefaultDownloadDir(string traversalPath)
    {
        var parsed = new ParsedTorrent
        {
            InfoHash = "2222333344445555666677778888999900001111",
            Name = "TraversalEscapeAttempt",
            PieceLength = 16384,
            TotalSize = 16384,
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 202;
            return insertedTorrent;
        });

        await this.service.AddFromParsedTorrentAsync(parsed, category: "movies", savePath: traversalPath);

        insertedTorrent.Should().NotBeNull();
        insertedTorrent.SavePath.Should().Be("/downloads");
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenSavePathIsAllowedStrictSubPath_AcceptsSavePath()
    {
        var parsed = new ParsedTorrent
        {
            InfoHash = "3333444455556666777788889999000011112222",
            Name = "ValidSubPathTorrent",
            PieceLength = 16384,
            TotalSize = 16384,
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 203;
            return insertedTorrent;
        });

        await this.service.AddFromParsedTorrentAsync(parsed, category: "movies", savePath: "/downloads/movies/subfolder");

        insertedTorrent.Should().NotBeNull();
        insertedTorrent.SavePath.Should().Be("/downloads/movies/subfolder");
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenSavePathEqualsAllowedRoot_AcceptsSavePath()
    {
        var parsed = new ParsedTorrent
        {
            InfoHash = "4444555566667777888899990000111122223333",
            Name = "ValidRootTorrent",
            PieceLength = 16384,
            TotalSize = 16384,
        };

        this.torrentRepository.GetByInfoHash(parsed.InfoHash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 204;
            return insertedTorrent;
        });

        await this.service.AddFromParsedTorrentAsync(parsed, category: "movies", savePath: "/downloads");

        insertedTorrent.Should().NotBeNull();
        insertedTorrent.SavePath.Should().Be("/downloads");
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenHybridTorrent_PopulatesV2InfoHashAndStoresInRepository()
    {
        var v1Hash = "1111111111111111111111111111111111111111";
        var v2Hash = "2222222222222222222222222222222222222222222222222222222222222222";

        var parsed = new ParsedTorrent
        {
            InfoHash = v1Hash,
            V1InfoHash = v1Hash,
            V2InfoHash = v2Hash,
            Name = "Hybrid.Torrent",
            PieceLength = 16384,
            TotalSize = 32768,
        };

        this.torrentRepository.GetByInfoHash(v1Hash).Returns((Torrent)null!);
        this.torrentRepository.GetByInfoHash(v2Hash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 205;
            return insertedTorrent;
        });

        var result = await this.service.AddFromParsedTorrentAsync(parsed, category: "movies", savePath: "/downloads");

        result.Should().NotBeNull();
        insertedTorrent.Should().NotBeNull();
        insertedTorrent.InfoHash.Should().Be(v1Hash);
        insertedTorrent.V2InfoHash.Should().Be(v2Hash);
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WhenTorrentExistsByV2InfoHash_ReturnsExistingWithoutDuplicateInsert()
    {
        var v1Hash = "1111111111111111111111111111111111111111";
        var v2Hash = "2222222222222222222222222222222222222222222222222222222222222222";

        var existing = new Torrent
        {
            Id = 42,
            Name = "Existing Hybrid",
            InfoHash = v1Hash,
            V2InfoHash = v2Hash,
        };

        var parsed = new ParsedTorrent
        {
            InfoHash = v1Hash,
            V2InfoHash = v2Hash,
            Name = "Duplicate Hybrid",
            PieceLength = 16384,
            TotalSize = 32768,
        };

        this.torrentRepository.GetByInfoHash(v1Hash).Returns((Torrent)null!);
        this.torrentRepository.GetByInfoHash(v2Hash).Returns(existing);

        var result = await this.service.AddFromParsedTorrentAsync(parsed, category: "movies", savePath: "/downloads");

        result.Should().NotBeNull();
        result.Id.Should().Be(42);
        this.torrentRepository.DidNotReceive().Insert(Arg.Any<Torrent>());
    }

    [Test]
    public async Task AddFromMagnetAsync_WhenHybridMagnet_PopulatesV2InfoHash()
    {
        var v1Hash = "1111111111111111111111111111111111111111";
        var v2Hash = "2222222222222222222222222222222222222222222222222222222222222222";
        var magnetUri = $"magnet:?xt=urn:btih:{v1Hash}&xt=urn:btmh:1220{v2Hash}&dn=HybridMagnet";

        this.torrentRepository.GetByInfoHash(v1Hash).Returns((Torrent)null!);
        this.torrentRepository.GetByInfoHash(v2Hash).Returns((Torrent)null!);

        Torrent insertedTorrent = null!;
        this.torrentRepository.Insert(Arg.Any<Torrent>()).Returns(callInfo =>
        {
            insertedTorrent = callInfo.Arg<Torrent>();
            insertedTorrent.Id = 206;
            return insertedTorrent;
        });

        var result = await this.service.AddFromMagnetAsync(magnetUri, category: "movies", savePath: "/downloads");

        result.Should().NotBeNull();
        insertedTorrent.Should().NotBeNull();
        insertedTorrent.InfoHash.Should().Be(v1Hash);
        insertedTorrent.V2InfoHash.Should().Be(v2Hash);
    }

    [Test]
    public void Get_WhenTorrentIsSeedingAndRatioReached_DoesNotPublishRatioReachedOrSeedGoalReachedEvents()
    {
        var torrent = new Torrent
        {
            Id = 401,
            Name = "Seeding ISO",
            Status = TorrentStatus.Seeding,
            Progress = 1.0,
            Downloaded = 1_000_000,
            Uploaded = 2_000_000,
            TargetRatio = 1.5,
            DateCompleted = DateTime.UtcNow.AddHours(-1),
        };

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.Progress.Returns(1.0);
        task.DownloadedBytes.Returns(1_000_000);
        task.UploadedBytes.Returns(2_000_000);
        task.DownloadSpeed.Returns(0);
        task.UploadSpeed.Returns(1000);

        this.torrentRepository.Get(401).Returns(torrent);
        this.downloadEngine.GetTask(401).Returns(task);

        var result = this.service.Get(401);

        result.Should().NotBeNull();
        result.Ratio.Should().Be(2.0);
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentRatioReachedEvent>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentSeedGoalReachedEvent>());
    }

    [Test]
    public void GetAll_WhenTorrentIsSeedingAndRatioReached_DoesNotPublishRatioReachedOrSeedGoalReachedEvents()
    {
        var torrent = new Torrent
        {
            Id = 402,
            Name = "Seeding ISO 2",
            Status = TorrentStatus.Seeding,
            Progress = 1.0,
            Downloaded = 1_000_000,
            Uploaded = 3_000_000,
            TargetRatio = 2.0,
            QueuePosition = 1,
            DateCompleted = DateTime.UtcNow.AddHours(-1),
        };

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.Progress.Returns(1.0);
        task.DownloadedBytes.Returns(1_000_000);
        task.UploadedBytes.Returns(3_000_000);
        task.DownloadSpeed.Returns(0);
        task.UploadSpeed.Returns(1000);

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });
        this.downloadEngine.GetTask(402).Returns(task);

        var results = this.service.GetAll().ToList();

        results.Should().HaveCount(1);
        results[0].Ratio.Should().Be(3.0);
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentRatioReachedEvent>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentSeedGoalReachedEvent>());
    }

    [Test]
    public void Get_WhenTorrentIsStalled_DoesNotPublishTorrentStalledEvent()
    {
        var torrent = new Torrent
        {
            Id = 403,
            Name = "Stalled ISO",
            Status = TorrentStatus.Downloading,
            Progress = 0.5,
            Downloaded = 500_000,
            TotalSize = 1_000_000,
            DateAdded = DateTime.UtcNow.AddMinutes(-30),
        };

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Downloading);
        task.Progress.Returns(0.5);
        task.DownloadedBytes.Returns(500_000);
        task.DownloadSpeed.Returns(0);
        task.UploadSpeed.Returns(0);

        this.torrentRepository.Get(403).Returns(torrent);
        this.downloadEngine.GetTask(403).Returns(task);

        var result = this.service.Get(403);

        result.Should().NotBeNull();
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentStalledEvent>());
    }

    [Test]
    public void GetAll_WhenTorrentIsStalled_DoesNotPublishTorrentStalledEvent()
    {
        var torrent = new Torrent
        {
            Id = 404,
            Name = "Stalled ISO 2",
            Status = TorrentStatus.Downloading,
            Progress = 0.3,
            Downloaded = 300_000,
            TotalSize = 1_000_000,
            QueuePosition = 1,
            DateAdded = DateTime.UtcNow.AddMinutes(-30),
        };

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Downloading);
        task.Progress.Returns(0.3);
        task.DownloadedBytes.Returns(300_000);
        task.DownloadSpeed.Returns(0);
        task.UploadSpeed.Returns(0);

        this.torrentRepository.All().Returns(new List<Torrent> { torrent });
        this.downloadEngine.GetTask(404).Returns(task);

        var results = this.service.GetAll().ToList();

        results.Should().HaveCount(1);
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<TorrentStalledEvent>());
    }

    [Test]
    public async Task AddFromParsedTorrentAsync_WithSequentialAndFirstLastOptions_PropagatesToModelAndEngine()
    {
        var parsed = new ParsedTorrent
        {
            Name = "Options ISO",
            InfoHash = "abc123def456",
            TotalSize = 1000,
            PieceCount = 10,
            PieceLength = 100,
        };

        var result = await this.service.AddFromParsedTorrentAsync(
            parsed,
            category: "movies",
            savePath: "/downloads",
            startPaused: false,
            rawBytes: null,
            sequentialDownload: true,
            firstLastPiecePriority: true);

        result.Should().NotBeNull();
        result.SequentialDownload.Should().BeTrue();
        result.FirstLastPiecePriority.Should().BeTrue();

        await this.downloadEngine.Received(1).SetSequentialDownloadAsync(result.Id, true);
        await this.downloadEngine.Received(1).SetFirstLastPiecePriorityAsync(result.Id, true);
    }

    [Test]
    public async Task AddFromMagnetAsync_WithSequentialAndFirstLastOptions_PropagatesToModelAndEngine()
    {
        var magnetUri = "magnet:?xt=urn:btih:fedcba9876543210fedcba9876543210fedcba98&dn=MagnetOptions";

        var result = await this.service.AddFromMagnetAsync(
            magnetUri,
            category: "tv",
            savePath: "/downloads",
            startPaused: false,
            sequentialDownload: true,
            firstLastPiecePriority: true);

        result.Should().NotBeNull();
        result.SequentialDownload.Should().BeTrue();
        result.FirstLastPiecePriority.Should().BeTrue();

        await this.downloadEngine.Received(1).SetSequentialDownloadAsync(result.Id, true);
        await this.downloadEngine.Received(1).SetFirstLastPiecePriorityAsync(result.Id, true);
    }

    [Test]
    public async Task UpdateAsync_WhenSequentialOrFirstLastChanged_PropagatesToEngine()
    {
        var existing = new Torrent
        {
            Id = 555,
            Name = "Update Options",
            SequentialDownload = false,
            FirstLastPiecePriority = false,
        };
        this.torrentRepository.Get(555).Returns(existing);
        this.torrentRepository.Update(Arg.Any<Torrent>()).Returns(callInfo => callInfo.Arg<Torrent>());

        var updatedTorrent = new Torrent
        {
            Id = 555,
            Name = "Update Options",
            SequentialDownload = true,
            FirstLastPiecePriority = true,
        };

        var result = await this.service.UpdateAsync(updatedTorrent);

        result.SequentialDownload.Should().BeTrue();
        result.FirstLastPiecePriority.Should().BeTrue();
        await this.downloadEngine.Received(1).SetSequentialDownloadAsync(555, true);
        await this.downloadEngine.Received(1).SetFirstLastPiecePriorityAsync(555, true);
    }

    [Test]
    public async Task SetSequentialDownloadAsync_UpdatesRepositoryAndEngine()
    {
        var torrent = new Torrent
        {
            Id = 601,
            Name = "Seq Test",
            SequentialDownload = false,
        };
        this.torrentRepository.Get(601).Returns(torrent);

        await this.service.SetSequentialDownloadAsync(601, true);

        torrent.SequentialDownload.Should().BeTrue();
        this.torrentRepository.Received(1).Update(torrent);
        await this.downloadEngine.Received(1).SetSequentialDownloadAsync(601, true);
    }

    [Test]
    public async Task SetFirstLastPiecePriorityAsync_UpdatesRepositoryAndEngine()
    {
        var torrent = new Torrent
        {
            Id = 602,
            Name = "FirstLast Test",
            FirstLastPiecePriority = false,
        };
        this.torrentRepository.Get(602).Returns(torrent);

        await this.service.SetFirstLastPiecePriorityAsync(602, true);

        torrent.FirstLastPiecePriority.Should().BeTrue();
        this.torrentRepository.Received(1).Update(torrent);
        await this.downloadEngine.Received(1).SetFirstLastPiecePriorityAsync(602, true);
    }

    [Test]
    public void Get_MultipleQueries_PreservesCumulativeUploadAndRatioAcrossQueries()
    {
        var dbTorrent = new Torrent
        {
            Id = 801,
            Name = "Cumulative Upload Torrent",
            TotalSize = 1000,
            Downloaded = 1000,
            Uploaded = 0,
            Progress = 1.0,
            Status = TorrentStatus.Seeding,
        };

        this.torrentRepository.Get(801).Returns(_ => new Torrent
        {
            Id = dbTorrent.Id,
            Name = dbTorrent.Name,
            TotalSize = dbTorrent.TotalSize,
            Downloaded = dbTorrent.Downloaded,
            Uploaded = dbTorrent.Uploaded,
            Progress = dbTorrent.Progress,
            Status = dbTorrent.Status,
        });
        this.torrentRepository.Update(Arg.Any<Torrent>()).Returns(ci =>
        {
            var updated = ci.Arg<Torrent>();
            dbTorrent.Uploaded = updated.Uploaded;
            dbTorrent.Downloaded = updated.Downloaded;
            dbTorrent.Ratio = updated.Ratio;
            return updated;
        });

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.Progress.Returns(1.0);
        task.DownloadedBytes.Returns(1000);
        task.UploadedBytes.Returns(100);
        this.downloadEngine.GetTask(801).Returns(task);

        // Query 1: Initial sync with 100 session uploaded bytes
        var result1 = this.service.Get(801);
        result1.Uploaded.Should().Be(100);
        result1.Ratio.Should().Be(0.1);
        dbTorrent.Uploaded.Should().Be(100);

        // Query 2: Subsequent query with same session uploaded bytes (should not drop or double)
        var result2 = this.service.Get(801);
        result2.Uploaded.Should().Be(100);
        result2.Ratio.Should().Be(0.1);
        dbTorrent.Uploaded.Should().Be(100);

        // Query 3: Task reports 150 session bytes
        task.UploadedBytes.Returns(150);
        var result3 = this.service.Get(801);
        result3.Uploaded.Should().Be(150);
        result3.Ratio.Should().Be(0.15);
        dbTorrent.Uploaded.Should().Be(150);

        // Query 4: Subsequent query with 150 session bytes preserves state
        var result4 = this.service.Get(801);
        result4.Uploaded.Should().Be(150);
        result4.Ratio.Should().Be(0.15);
    }

    [Test]
    public void GetAll_MultipleQueries_PreservesCumulativeUploadAndRatioAcrossQueries()
    {
        var dbTorrent = new Torrent
        {
            Id = 802,
            Name = "GetAll Cumulative Torrent",
            TotalSize = 2000,
            Downloaded = 2000,
            Uploaded = 500,
            Progress = 1.0,
            Status = TorrentStatus.Seeding,
            QueuePosition = 1,
        };

        this.torrentRepository.All().Returns(_ => new List<Torrent>
        {
            new()
            {
                Id = dbTorrent.Id,
                Name = dbTorrent.Name,
                TotalSize = dbTorrent.TotalSize,
                Downloaded = dbTorrent.Downloaded,
                Uploaded = dbTorrent.Uploaded,
                Progress = dbTorrent.Progress,
                Status = dbTorrent.Status,
                QueuePosition = dbTorrent.QueuePosition,
            },
        });
        this.torrentRepository.Update(Arg.Any<Torrent>()).Returns(ci =>
        {
            var updated = ci.Arg<Torrent>();
            dbTorrent.Uploaded = updated.Uploaded;
            dbTorrent.Downloaded = updated.Downloaded;
            dbTorrent.Ratio = updated.Ratio;
            return updated;
        });

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.Progress.Returns(1.0);
        task.DownloadedBytes.Returns(2000);
        task.UploadedBytes.Returns(250); // 250 session bytes on top of 500 DB baseline
        this.downloadEngine.GetTask(802).Returns(task);

        // Query 1
        var results1 = this.service.GetAll().ToList();
        results1.Should().HaveCount(1);
        results1[0].Uploaded.Should().Be(750); // 500 DB baseline + 250 session
        results1[0].Ratio.Should().Be(0.375);
        dbTorrent.Uploaded.Should().Be(750);

        // Query 2: Same session bytes, fresh model loaded from repository
        var results2 = this.service.GetAll().ToList();
        results2.Should().HaveCount(1);
        results2[0].Uploaded.Should().Be(750);
        results2[0].Ratio.Should().Be(0.375);

        // Query 3: Task uploads more bytes
        task.UploadedBytes.Returns(350);
        var results3 = this.service.GetAll().ToList();
        results3.Should().HaveCount(1);
        results3[0].Uploaded.Should().Be(850); // 500 DB baseline + 350 session
        results3[0].Ratio.Should().Be(0.425);
    }

    [Test]
    public void Get_AppRestartSimulation_AccumulatesDbBaselineAndSessionBytesWithoutDropping()
    {
        var dbTorrent = new Torrent
        {
            Id = 803,
            Name = "Restart Torrent",
            TotalSize = 1000,
            Downloaded = 1000,
            Uploaded = 2000,
            Progress = 1.0,
            Status = TorrentStatus.Seeding,
        };

        this.torrentRepository.Get(803).Returns(_ => new Torrent
        {
            Id = dbTorrent.Id,
            Name = dbTorrent.Name,
            TotalSize = dbTorrent.TotalSize,
            Downloaded = dbTorrent.Downloaded,
            Uploaded = dbTorrent.Uploaded,
            Progress = dbTorrent.Progress,
            Status = dbTorrent.Status,
        });
        this.torrentRepository.Update(Arg.Any<Torrent>()).Returns(ci =>
        {
            var updated = ci.Arg<Torrent>();
            dbTorrent.Uploaded = updated.Uploaded;
            dbTorrent.Downloaded = updated.Downloaded;
            dbTorrent.Ratio = updated.Ratio;
            return updated;
        });

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.Progress.Returns(1.0);
        task.DownloadedBytes.Returns(0); // 0 session downloaded
        task.UploadedBytes.Returns(300); // 300 session uploaded after restart
        this.downloadEngine.GetTask(803).Returns(task);

        var result = this.service.Get(803);

        result.Uploaded.Should().Be(2300); // 2000 DB baseline + 300 session bytes
        result.Ratio.Should().Be(2.3);
        dbTorrent.Uploaded.Should().Be(2300);

        // Multiple subsequent queries preserve stats
        var resultAfter = this.service.Get(803);
        resultAfter.Uploaded.Should().Be(2300);
        resultAfter.Ratio.Should().Be(2.3);
    }

    [Test]
    public void Get_WhenEngineTaskRestartsMidSession_PreservesLifetimeUpload()
    {
        var dbTorrent = new Torrent
        {
            Id = 804,
            Name = "Engine Task Restart Torrent",
            TotalSize = 1000,
            Downloaded = 1000,
            Uploaded = 1000,
            Progress = 1.0,
            Status = TorrentStatus.Seeding,
        };

        this.torrentRepository.Get(804).Returns(_ => new Torrent
        {
            Id = dbTorrent.Id,
            Name = dbTorrent.Name,
            TotalSize = dbTorrent.TotalSize,
            Downloaded = dbTorrent.Downloaded,
            Uploaded = dbTorrent.Uploaded,
            Progress = dbTorrent.Progress,
            Status = dbTorrent.Status,
        });
        this.torrentRepository.Update(Arg.Any<Torrent>()).Returns(ci =>
        {
            var updated = ci.Arg<Torrent>();
            dbTorrent.Uploaded = updated.Uploaded;
            dbTorrent.Downloaded = updated.Downloaded;
            dbTorrent.Ratio = updated.Ratio;
            return updated;
        });

        var task = Substitute.For<IDownloadTask>();
        task.Status.Returns(TorrentStatus.Seeding);
        task.Progress.Returns(1.0);
        task.DownloadedBytes.Returns(1000);
        task.UploadedBytes.Returns(500);
        this.downloadEngine.GetTask(804).Returns(task);

        // Initial session: 1000 baseline + 500 session = 1500
        var result1 = this.service.Get(804);
        result1.Uploaded.Should().Be(1500);
        dbTorrent.Uploaded.Should().Be(1500);

        // Engine task is restarted: UploadedBytes resets to 20
        task.UploadedBytes.Returns(20);
        var result2 = this.service.Get(804);
        result2.Uploaded.Should().Be(1520); // 1500 previous lifetime + 20 new session
        result2.Ratio.Should().Be(1.52);
        dbTorrent.Uploaded.Should().Be(1520);
    }

    [Test]
    public void Handle_TorrentMetadataReceivedEvent_UpdatesTorrentAndInsertsFiles()
    {
        var torrent = new Torrent
        {
            Id = 55,
            Name = "aabbccddeeff00112233445566778899aabbccdd",
            InfoHash = "aabbccddeeff00112233445566778899aabbccdd",
            TotalSize = 0,
            PieceCount = 0,
            PieceLength = 0,
        };

        this.torrentRepository.Get(55).Returns(torrent);
        this.fileRepository.GetByTorrentId(55).Returns(new List<TorrentFile>());

        var metadataFiles = new List<TorrentFile>
        {
            new() { TorrentId = 55, Path = "video.mp4", Size = 5000000, PieceOffset = 0, PieceCount = 10 },
        };

        var metadataEvent = new TorrentMetadataReceivedEvent
        {
            TorrentId = 55,
            InfoHash = "aabbccddeeff00112233445566778899aabbccdd",
            Name = "Resolved Movie Name",
            TotalSize = 5000000,
            PieceCount = 10,
            PieceLength = 524288,
            Files = metadataFiles,
        };

        this.service.Handle(metadataEvent);

        torrent.Name.Should().Be("Resolved Movie Name");
        torrent.TotalSize.Should().Be(5000000);
        torrent.PieceCount.Should().Be(10);
        torrent.PieceLength.Should().Be(524288);

        this.torrentRepository.Received(1).Update(torrent);
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<TorrentUpdatedEvent>(e => e.Torrent.Id == 55));
        this.fileRepository.Received(1).InsertMany(Arg.Is<List<TorrentFile>>(l => l.Count == 1 && l[0].Path == "video.mp4"));
    }

    [Test]
    public async Task Handle_TorrentMetadataReceivedEvent_AppliesPendingSubfolderLayout()
    {
        var torrent = new Torrent
        {
            Id = 107610,
            Name = "aabbccddeeff00112233445566778899aabbccdd",
            InfoHash = "aabbccddeeff00112233445566778899aabbccdd",
            TotalSize = 0,
        };

        this.torrentRepository.Get(107610).Returns(torrent);
        this.fileRepository.GetByTorrentId(107610).Returns(new List<TorrentFile>());
        this.downloadEngine.RenameFileAsync(107610, "video.mp4", "ResolvedMovie/video.mp4").Returns(true);
        PendingTorrentContentLayout.Remember(107610, TorrentContentLayout.Subfolder);

        try
        {
            var metadataFiles = new List<TorrentFile>
            {
                new() { TorrentId = 107610, Path = "video.mp4", Size = 5000000 },
            };

            this.service.Handle(new TorrentMetadataReceivedEvent
            {
                TorrentId = 107610,
                InfoHash = torrent.InfoHash,
                Name = "ResolvedMovie",
                TotalSize = 5000000,
                PieceCount = 1,
                PieceLength = 524288,
                Files = metadataFiles,
            });

            await this.downloadEngine.Received(1).RenameFileAsync(107610, "video.mp4", "ResolvedMovie/video.mp4");
            PendingTorrentContentLayout.TryTake(107610, out _).Should().BeFalse();
        }
        finally
        {
            PendingTorrentContentLayout.TryTake(107610, out _);
        }
    }

    [Test]
    public void SyncWithEngine_UsesProgressTimesTotalSizeInsteadOfSessionBytes()
    {
        var torrent = new Torrent
        {
            Id = 88,
            Name = "Sync Precision Test",
            TotalSize = 1000000000,
            Progress = 0.5,
            Downloaded = 1000,
            Status = TorrentStatus.Downloading,
        };

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.Status.Returns(TorrentStatus.Downloading);
        mockTask.Progress.Returns(0.5000001);
        mockTask.DownloadedBytes.Returns(100L); // Session socket counter after restart
        mockTask.TotalBytes.Returns(1000000000L);
        mockTask.DownloadSpeed.Returns(5000000L);
        mockTask.UploadSpeed.Returns(100000L);
        mockTask.ConnectedSeeders.Returns(15);
        mockTask.ConnectedLeechers.Returns(25);

        this.downloadEngine.GetTask(88).Returns(mockTask);
        this.torrentRepository.Get(88).Returns(torrent);

        var result = this.service.Get(88);

        result.Should().NotBeNull();
        result.Downloaded.Should().Be(500000100L);
        result.DownloadSpeed.Should().Be(5000000L);
        result.UploadSpeed.Should().Be(100000L);
        result.Seeders.Should().Be(15);
        result.Leechers.Should().Be(25);
    }

    [Test]
    public void SyncWithEngine_WhenTorrentTotalSizeZeroAndTaskReportsTotalBytes_UpdatesTotalSize()
    {
        var torrent = new Torrent
        {
            Id = 89,
            Name = "Zero Size Test",
            TotalSize = 0,
            Progress = 0.0,
            Status = TorrentStatus.Downloading,
        };

        var mockTask = Substitute.For<IDownloadTask>();
        mockTask.Status.Returns(TorrentStatus.Downloading);
        mockTask.Progress.Returns(0.1);
        mockTask.DownloadedBytes.Returns(100000L);
        mockTask.TotalBytes.Returns(1000000L);

        this.downloadEngine.GetTask(89).Returns(mockTask);
        this.torrentRepository.Get(89).Returns(torrent);

        var result = this.service.Get(89);

        result.Should().NotBeNull();
        result.TotalSize.Should().Be(1000000L);
        result.Downloaded.Should().Be(100000L);
    }
}
