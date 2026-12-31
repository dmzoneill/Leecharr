// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Common.Disk;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.Extraction;
using NzbDrone.Core.Messaging.Events;
using NzbDrone.Core.Torrents;

namespace Leecharr.Core.Test.Extraction;

[TestFixture]
public class ArchiveExtractorEventHandlerTest
{
    private IArchiveExtractorService extractorService = null!;
    private ITorrentFileService torrentFileService = null!;
    private IDiskProvider diskProvider = null!;
    private IEventAggregator eventAggregator = null!;
    private IConfigService configService = null!;
    private ArchiveExtractorEventHandler handler = null!;

    [SetUp]
    public void SetUp()
    {
        this.extractorService = Substitute.For<IArchiveExtractorService>();
        this.torrentFileService = Substitute.For<ITorrentFileService>();
        this.diskProvider = Substitute.For<IDiskProvider>();
        this.eventAggregator = Substitute.For<IEventAggregator>();
        this.configService = Substitute.For<IConfigService>();

        this.handler = new ArchiveExtractorEventHandler(
            this.extractorService,
            this.torrentFileService,
            this.diskProvider,
            this.eventAggregator,
            this.configService);
    }

    [TestCase("movie.rar", false)]
    [TestCase("movie.part01.rar", false)]
    [TestCase("movie.part1.rar", false)]
    [TestCase("movie.r00", true)]
    [TestCase("movie.001", false)]
    [TestCase("movie.7z.001", false)]
    [TestCase("movie.rar.001", false)]
    [TestCase("movie.zip.001", false)]
    [TestCase("movie.z01", true)]
    [TestCase("movie.zip", false)]
    [TestCase("movie.7z", false)]
    [TestCase("movie.part02.rar", true)]
    [TestCase("movie.part2.rar", true)]
    [TestCase("movie.part10.rar", true)]
    [TestCase("movie.r01", true)]
    [TestCase("movie.r02", true)]
    [TestCase("movie.002", true)]
    [TestCase("movie.003", true)]
    [TestCase("movie.z02", true)]
    [TestCase("movie.z99", true)]
    [TestCase("movie.7z.002", true)]
    [TestCase("movie.zip.003", true)]
    public void IsSecondaryVolume_IdentifiesPrimaryAndSecondaryArchiveVolumes(string filePath, bool isSecondary)
    {
        ArchiveExtractorEventHandler.IsSecondaryVolume(filePath).Should().Be(isSecondary);
    }

    [TestCase(null, null)]
    [TestCase("", null)]
    [TestCase("pass1,pass2", new[] { "pass1", "pass2" })]
    [TestCase("pass1;pass2", new[] { "pass1", "pass2" })]
    [TestCase("p@ss\\,word", new[] { "p@ss,word" })]
    [TestCase("p@ss\\;word", new[] { "p@ss;word" })]
    [TestCase(" leading", new[] { " leading" })]
    [TestCase("trail ", new[] { "trail " })]
    [TestCase("a\\nb", new[] { "a\nb" })]
    [TestCase("back\\\\slash", new[] { "back\\slash" })]
    public void ParseArchivePasswordList_ParsesSeparatorsAndEscapes(string input, string[] expected)
    {
        var result = ArchiveExtractorEventHandler.ParseArchivePasswordList(input!);
        if (expected == null)
        {
            result.Should().BeNull();
        }
        else
        {
            result.Should().BeEquivalentTo(expected, options => options.WithStrictOrdering());
        }
    }

    [Test]
    public void ParseArchivePasswordList_HandlesEveryLoopPath()
    {
        var cases = new (string Name, string Input, string[] Expected)[]
        {
            ("ordinary characters", "plain", ["plain"]),
            ("escaped separators", "a\\,b\\;c\\nd\\re\\\\f", ["a,b;c\nd\re\\f"]),
            ("escaped unknown character", "a\\x,b", ["ax", "b"]),
            ("trailing backslash", "first,last\\", ["first", "last\\"]),
            ("only trailing backslash", "\\", ["\\"]),
            ("escaped trailing backslash", "a\\\\", ["a\\"]),
            ("single separators", "a,b;c\nd\re", ["a", "b", "c", "d", "e"]),
            ("windows line endings", "a\r\nb\r\nc", ["a", "b", "c"]),
            ("repeated and surrounding separators", ",\r\na;;,b\r", ["a", "b"]),
            ("carriage return before later newline", "a\r,b\nc", ["a", "b", "c"]),
        };

        foreach (var testCase in cases)
        {
            var result = ArchiveExtractorEventHandler.ParseArchivePasswordList(testCase.Input);

            result.Should().Equal(testCase.Expected, testCase.Name);
        }

        ArchiveExtractorEventHandler.ParseArchivePasswordList(",;" + Environment.NewLine).Should().BeNull();
    }

    [Test]
    public async Task Handle_WhenArchivePasswordsConfigured_PassesParsedCandidatesToExtractor()
    {
        this.configService.AutoExtractArchives.Returns(true);
        this.configService.GetValue("ArchivePassword", (string)null).Returns((string)null);
        this.configService.GetValue("ArchivePasswords", (string)null).Returns("p@ss\\,word,plain");

        var torrent = new Torrent { Id = 20, Name = "Test", SavePath = "/downloads/Test" };
        var files = new List<TorrentFile> { new() { Id = 1, TorrentId = 20, Path = "file.rar", Size = 1000 } };
        this.torrentFileService.GetFiles(20).Returns(files);
        this.extractorService.IsArchiveFile("file.rar").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call => !call.Arg<string>().Contains(".leecharr_extracted"));
        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        await this.handler.HandleAsync(new TorrentDownloadCompletedEvent(torrent));

        await this.extractorService.Received(1).ExtractArchiveAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Is<IReadOnlyList<string>>(p => p != null && p.Count == 2 && p[0] == "p@ss,word" && p[1] == "plain"),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public void Handle_WhenAutoExtractDisabled_DoesNotExtract()
    {
        this.configService.AutoExtractArchives.Returns(false);
        this.configService.GetValueBoolean("AutoExtract", false).Returns(false);
        this.configService.GetValueBoolean("AutoExtractEnabled", false).Returns(false);

        var torrent = new Torrent { Id = 1, Name = "Test.Movie", SavePath = "/downloads/Test.Movie" };
        var message = new TorrentDownloadCompletedEvent(torrent);

        this.handler.Handle(message);

        this.torrentFileService.DidNotReceive().GetFiles(Arg.Any<int>());
        this.extractorService.DidNotReceive().ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public void Handle_WhenMessageOrTorrentIsNull_DoesNotThrowOrExtract()
    {
        this.handler.Handle(null!);
        this.handler.Handle(new TorrentDownloadCompletedEvent(null!));

        this.torrentFileService.DidNotReceive().GetFiles(Arg.Any<int>());
    }

    [Test]
    public async Task Handle_WhenAutoExtractEnabled_ExtractsOnlyPrimaryVolumeAndPublishesEvent()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 10, Name = "Movie.MultiPart", SavePath = "/downloads/Movie.MultiPart" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 10, Path = "movie.part01.rar", Size = 50000000 },
            new() { Id = 2, TorrentId = 10, Path = "movie.part02.rar", Size = 50000000 },
            new() { Id = 3, TorrentId = 10, Path = "movie.part03.rar", Size = 50000000 },
            new() { Id = 4, TorrentId = 10, Path = "sample.nfo", Size = 1000 },
        };

        this.torrentFileService.GetFiles(10).Returns(files);
        this.extractorService.IsArchiveFile("movie.part01.rar").Returns(true);
        this.extractorService.IsArchiveFile("movie.part02.rar").Returns(true);
        this.extractorService.IsArchiveFile("movie.part03.rar").Returns(true);
        this.extractorService.IsArchiveFile("sample.nfo").Returns(false);

        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call =>
        {
            var path = call.Arg<string>();
            return !path.Contains(".leecharr_extracted");
        });
        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        var received = signal.Wait(TimeSpan.FromSeconds(3));
        received.Should().BeTrue();

        // Exactly one extraction call for the primary volume part01
        await this.extractorService.Received(1).ExtractArchiveAsync(
            Arg.Is<string>(p => p.EndsWith("movie.part01.rar")),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());

        this.eventAggregator.Received(1).PublishEvent(Arg.Is<ArchiveExtractionCompletedEvent>(e =>
            e.Torrent.Id == 10 &&
            e.ArchivePath.EndsWith("movie.part01.rar")));

        // Verifies receipt marker was written
        this.diskProvider.Received().WriteAllText(
            Arg.Is<string>(p => p.Contains(".leecharr_extracted_movie.part01.rar")),
            Arg.Any<string>());
    }

    [Test]
    public void Handle_WhenExtractionFails_PublishesArchiveExtractionFailedEvent()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 20, Name = "Corrupt.Archive", SavePath = "/downloads/Corrupt.Archive" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 20, Path = "corrupt.zip", Size = 50000 },
        };

        this.torrentFileService.GetFiles(20).Returns(files);
        this.extractorService.IsArchiveFile("corrupt.zip").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call =>
        {
            var path = call.Arg<string>();
            return !path.Contains(".leecharr_extracted");
        });
        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionFailedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        var received = signal.Wait(TimeSpan.FromSeconds(3));
        received.Should().BeTrue();

        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>());
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<ArchiveExtractionFailedEvent>(e =>
            e.Torrent.Id == 20 &&
            e.ArchivePath.EndsWith("corrupt.zip")));
    }

    [Test]
    public void Handle_WhenExtractionFails_DoesNotDeleteUnrelatedLeecharrTmpStagingFiles()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var destDir = "/downloads/Shared.Category";
        var unrelatedStaging = Path.Combine(destDir, "other-torrent.mkv.leecharr.tmp");

        var torrent = new Torrent { Id = 21, Name = "Corrupt.Archive", SavePath = destDir };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 21, Path = "corrupt.zip", Size = 50000 },
        };

        this.torrentFileService.GetFiles(21).Returns(files);
        this.extractorService.IsArchiveFile("corrupt.zip").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call =>
        {
            var path = call.Arg<string>();
            return !path.Contains(".leecharr_extracted");
        });
        this.diskProvider.FolderExists(destDir).Returns(true);
        this.diskProvider.GetFiles(destDir, true).Returns(new[] { unrelatedStaging, Path.Combine(destDir, "corrupt.zip.leecharr.tmp") });
        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionFailedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        signal.Wait(TimeSpan.FromSeconds(3)).Should().BeTrue();
        this.diskProvider.DidNotReceive().DeleteFile(Arg.Is<string>(p => p.EndsWith(".leecharr.tmp", StringComparison.OrdinalIgnoreCase)));
    }

    [Test]
    public void Handle_WhenExtractionThrows_DoesNotSweepLeecharrTmpUnderSavePath()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var destDir = "/downloads/Shared.Category";
        var unrelatedStaging = Path.Combine(destDir, "completed-copy.mkv.leecharr.tmp");
        var torrent = new Torrent { Id = 22, Name = "Broken.Handler", SavePath = destDir };

        this.torrentFileService.GetFiles(22).Returns(_ => throw new InvalidOperationException("simulated failure"));
        this.diskProvider.FolderExists(destDir).Returns(true);
        this.diskProvider.GetFiles(destDir, true).Returns(new[] { unrelatedStaging });

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionFailedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        signal.Wait(TimeSpan.FromSeconds(3)).Should().BeTrue();
        this.diskProvider.DidNotReceive().DeleteFile(Arg.Any<string>());
    }

    [Test]
    public void Handle_WhenDiskSpaceInsufficient_AbortsExtractionAndPublishesFailedEvent()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 25, Name = "Large.Archive", SavePath = "/downloads/Large.Archive" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 25, Path = "large.zip", Size = 100_000_000 },
        };

        this.torrentFileService.GetFiles(25).Returns(files);
        this.extractorService.IsArchiveFile("large.zip").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call =>
        {
            var path = call.Arg<string>();
            return !path.Contains(".leecharr_extracted");
        });
        this.diskProvider.GetAvailableSpace(Arg.Any<string>()).Returns(140_000_000L);

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionFailedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        var received = signal.Wait(TimeSpan.FromSeconds(3));
        received.Should().BeTrue();

        this.extractorService.DidNotReceive().ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>());
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<ArchiveExtractionFailedEvent>(e =>
            e.Torrent.Id == 25 &&
            e.ErrorMessage.Contains("Insufficient free disk space")));
    }

    [Test]
    public async Task Handle_WhenUnrelatedFilesShareArchivePrefix_UsesOnlyArchiveVolumesForDiskSpaceCheck()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 29, Name = "Movie.Pack", SavePath = "/downloads/Movie.Pack" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 29, Path = "Movie.rar", Size = 100_000_000 },
            new() { Id = 2, TorrentId = 29, Path = "Movie.mkv", Size = 2_000_000_000 },
            new() { Id = 3, TorrentId = 29, Path = "MovieSample.mkv", Size = 50_000_000 },
            new() { Id = 4, TorrentId = 29, Path = "Movie.nfo", Size = 1000 },
        };

        this.torrentFileService.GetFiles(29).Returns(files);
        this.extractorService.IsArchiveFile("Movie.rar").Returns(true);
        this.extractorService.IsArchiveFile(Arg.Is<string>(p => p != "Movie.rar")).Returns(false);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call => !call.Arg<string>().Contains(".leecharr_extracted"));
        this.diskProvider.GetAvailableSpace(Arg.Any<string>()).Returns(160_000_000L);
        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        var received = signal.Wait(TimeSpan.FromSeconds(3));
        received.Should().BeTrue();

        await this.extractorService.Received(1).ExtractArchiveAsync(
            Arg.Is<string>(p => p.EndsWith("Movie.rar")),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<ArchiveExtractionFailedEvent>());
    }

    [Test]
    public async Task Handle_WhenDiskSpaceSufficient_ProceedsWithExtraction()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 26, Name = "Sufficient.Space.Archive", SavePath = "/downloads/Sufficient.Space.Archive" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 26, Path = "archive.zip", Size = 100_000_000 },
        };

        this.torrentFileService.GetFiles(26).Returns(files);
        this.extractorService.IsArchiveFile("archive.zip").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call =>
        {
            var path = call.Arg<string>();
            return !path.Contains(".leecharr_extracted");
        });
        this.diskProvider.GetAvailableSpace(Arg.Any<string>()).Returns(200_000_000L); // 200 MB > 150 MB required
        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        var received = signal.Wait(TimeSpan.FromSeconds(3));
        received.Should().BeTrue();

        await this.extractorService.Received(1).ExtractArchiveAsync(
            Arg.Is<string>(p => p.EndsWith("archive.zip")),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<ArchiveExtractionCompletedEvent>(e => e.Torrent.Id == 26));
    }

    [Test]
    public async Task Handle_WhenAvailableDiskSpaceIsNull_ProceedsWithExtraction()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 27, Name = "Unknown.Space.Archive", SavePath = "/downloads/Unknown.Space.Archive" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 27, Path = "archive.zip", Size = 100_000_000 },
        };

        this.torrentFileService.GetFiles(27).Returns(files);
        this.extractorService.IsArchiveFile("archive.zip").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call =>
        {
            var path = call.Arg<string>();
            return !path.Contains(".leecharr_extracted");
        });
        this.diskProvider.GetAvailableSpace(Arg.Any<string>()).Returns((long?)null); // Space cannot be determined
        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        var received = signal.Wait(TimeSpan.FromSeconds(3));
        received.Should().BeTrue();

        await this.extractorService.Received(1).ExtractArchiveAsync(
            Arg.Is<string>(p => p.EndsWith("archive.zip")),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public void Handle_WhenMultiPartArchiveTotalSizeExceedsDiskSpace_AbortsExtraction()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 28, Name = "MultiPart.Large", SavePath = "/downloads/MultiPart.Large" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 28, Path = "large.part01.rar", Size = 50_000_000 },
            new() { Id = 2, TorrentId = 28, Path = "large.part02.rar", Size = 50_000_000 },
            new() { Id = 3, TorrentId = 28, Path = "large.part03.rar", Size = 50_000_000 },
        };

        this.torrentFileService.GetFiles(28).Returns(files);
        this.extractorService.IsArchiveFile("large.part01.rar").Returns(true);
        this.extractorService.IsArchiveFile("large.part02.rar").Returns(true);
        this.extractorService.IsArchiveFile("large.part03.rar").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call => !call.Arg<string>().Contains(".leecharr_extracted"));
        this.diskProvider.GetAvailableSpace(Arg.Any<string>()).Returns(200_000_000L); // 3 * 50 MB = 150 MB * 1.5 = 225 MB required > 200 MB available

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionFailedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        var received = signal.Wait(TimeSpan.FromSeconds(3));
        received.Should().BeTrue();

        this.extractorService.DidNotReceive().ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<ArchiveExtractionFailedEvent>(e =>
            e.Torrent.Id == 28 &&
            e.ErrorMessage.Contains("Insufficient free disk space")));
    }

    [Test]
    public async Task Handle_WhenSingleFileTorrent_ExtractsToParentDirectoryAndPublishesEvent()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var singleFilePath = Path.Combine(Path.GetTempPath(), "downloads", "single-movie.rar");
        var parentDir = Path.GetDirectoryName(Path.GetFullPath(singleFilePath))!;

        var torrent = new Torrent { Id = 30, Name = "SingleFile.Movie", SavePath = singleFilePath };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 30, Path = "single-movie.rar", Size = 50000000 },
        };

        this.torrentFileService.GetFiles(30).Returns(files);
        this.extractorService.IsArchiveFile("single-movie.rar").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call =>
        {
            var path = call.Arg<string>();
            return !path.Contains(".leecharr_extracted");
        });
        this.extractorService.ExtractArchiveAsync(singleFilePath, parentDir, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>())).Do(_ => signal.Set());

        this.handler.Handle(new TorrentDownloadCompletedEvent(torrent));

        var received = signal.Wait(TimeSpan.FromSeconds(3));
        received.Should().BeTrue();

        await this.extractorService.Received(1).ExtractArchiveAsync(singleFilePath, parentDir, Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        this.eventAggregator.Received(1).PublishEvent(Arg.Is<ArchiveExtractionCompletedEvent>(e =>
            e.Torrent.Id == 30 &&
            e.ArchivePath == singleFilePath &&
            e.DestinationDirectory == parentDir));
    }

    [Test]
    public async Task Handle_WhenPathTraversalOutsideRootDir_RefusesExtraction()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var savePath = Path.Combine(Path.GetTempPath(), "downloads", "my-folder");
        var torrent = new Torrent { Id = 40, Name = "Traversal.Movie", SavePath = savePath };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 40, Path = "../../../etc/evil.rar", Size = 50000 },
        };

        this.torrentFileService.GetFiles(40).Returns(files);
        this.extractorService.IsArchiveFile("../../../etc/evil.rar").Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(true);

        await this.handler.HandleAsync(new TorrentDownloadCompletedEvent(torrent));

        await this.extractorService.DidNotReceive().ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>());
    }

    [Test]
    public async Task Handle_WhenArchiveAlreadyExtractedByReceiptFile_SkipsReExtraction()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 50, Name = "Already.Extracted", SavePath = "/downloads/Already.Extracted" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 50, Path = "movie.rar", Size = 50000000 },
        };

        this.torrentFileService.GetFiles(50).Returns(files);
        this.extractorService.IsArchiveFile("movie.rar").Returns(true);

        // Simulate that archive file exists AND .leecharr_extracted_movie.rar receipt marker exists
        this.diskProvider.FileExists(Arg.Is<string>(p => p.EndsWith("movie.rar"))).Returns(true);
        this.diskProvider.FileExists(Arg.Is<string>(p => p.EndsWith(".leecharr_extracted_movie.rar"))).Returns(true);

        await this.handler.HandleAsync(new TorrentDownloadCompletedEvent(torrent));

        // Verify extraction was skipped idempotently
        await this.extractorService.DidNotReceive().ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>());
    }

    [Test]
    public async Task Handle_WhenArchiveAlreadyInGlobalReceiptFile_SkipsReExtraction()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 51, Name = "Global.Receipt.Torrent", SavePath = "/downloads/Global.Receipt.Torrent" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 51, Path = "video.zip", Size = 50000000 },
        };

        this.torrentFileService.GetFiles(51).Returns(files);
        this.extractorService.IsArchiveFile("video.zip").Returns(true);

        // Specific receipt does not exist, but global .leecharr_extracted exists and contains "video.zip"
        this.diskProvider.FileExists(Arg.Is<string>(p => p.EndsWith("video.zip"))).Returns(true);
        this.diskProvider.FileExists(Arg.Is<string>(p => p.EndsWith(".leecharr_extracted_video.zip"))).Returns(false);
        this.diskProvider.FileExists(Arg.Is<string>(p => p.EndsWith(".leecharr_extracted"))).Returns(true);
        this.diskProvider.ReadAllText(Arg.Is<string>(p => p.EndsWith(".leecharr_extracted"))).Returns("other.rar\nvideo.zip\n");

        await this.handler.HandleAsync(new TorrentDownloadCompletedEvent(torrent));

        await this.extractorService.DidNotReceive().ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        this.eventAggregator.DidNotReceive().PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>());
    }

    [Test]
    public async Task Handle_WhenGlobalReceiptContainsOnlySubstringOfFileName_StillExtracts()
    {
        this.configService.AutoExtractArchives.Returns(true);

        var torrent = new Torrent { Id = 52, Name = "Substring.Receipt.Torrent", SavePath = "/downloads/Substring.Receipt.Torrent" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 52, Path = "s01e01.rar", Size = 50000000 },
        };

        this.torrentFileService.GetFiles(52).Returns(files);
        this.extractorService.IsArchiveFile("s01e01.rar").Returns(true);

        this.diskProvider.FileExists(Arg.Is<string>(p => p.EndsWith("s01e01.rar"))).Returns(true);
        this.diskProvider.FileExists(Arg.Is<string>(p => p.EndsWith(".leecharr_extracted_s01e01.rar"))).Returns(false);
        this.diskProvider.FileExists(Arg.Is<string>(p => p.EndsWith(".leecharr_extracted"))).Returns(true);
        this.diskProvider.ReadAllText(Arg.Is<string>(p => p.EndsWith(".leecharr_extracted"))).Returns("show.s01e01.rar\n");
        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(true));

        await this.handler.HandleAsync(new TorrentDownloadCompletedEvent(torrent));

        await this.extractorService.Received(1).ExtractArchiveAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public void Constructor_SetsConcurrencyLimit_FromConfigServiceOrParameter()
    {
        this.configService.MaxConcurrentExtractions.Returns(4);
        var customHandler = new ArchiveExtractorEventHandler(
            this.extractorService,
            this.torrentFileService,
            this.diskProvider,
            this.eventAggregator,
            this.configService);

        customHandler.ConcurrencyLimit.Should().Be(4);
        customHandler.ConcurrencySemaphore.CurrentCount.Should().Be(4);

        var explicitHandler = new ArchiveExtractorEventHandler(
            this.extractorService,
            this.torrentFileService,
            this.diskProvider,
            this.eventAggregator,
            this.configService,
            maxConcurrentExtractions: 1);

        explicitHandler.ConcurrencyLimit.Should().Be(1);
        explicitHandler.ConcurrencySemaphore.CurrentCount.Should().Be(1);
    }

    [Test]
    public void Handle_ConcurrencyQueue_ThrottlesConcurrentExtractions()
    {
        this.configService.AutoExtractArchives.Returns(true);
        var customHandler = new ArchiveExtractorEventHandler(
            this.extractorService,
            this.torrentFileService,
            this.diskProvider,
            this.eventAggregator,
            this.configService,
            maxConcurrentExtractions: 1);

        var activeExtractions = 0;
        var maxObservedConcurrency = 0;
        var lockObj = new object();

        this.extractorService.IsArchiveFile(Arg.Any<string>()).Returns(true);
        this.diskProvider.FileExists(Arg.Any<string>()).Returns(call => !call.Arg<string>().Contains(".leecharr_extracted"));

        this.extractorService.ExtractArchiveAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                lock (lockObj)
                {
                    activeExtractions++;
                    if (activeExtractions > maxObservedConcurrency)
                    {
                        maxObservedConcurrency = activeExtractions;
                    }
                }

                await Task.Delay(100);

                lock (lockObj)
                {
                    activeExtractions--;
                }

                return true;
            });

        var torrent1 = new Torrent { Id = 101, Name = "Torrent.1", SavePath = "/downloads/Torrent.1" };
        var torrent2 = new Torrent { Id = 102, Name = "Torrent.2", SavePath = "/downloads/Torrent.2" };

        this.torrentFileService.GetFiles(101).Returns(new List<TorrentFile> { new() { Id = 1, TorrentId = 101, Path = "file1.zip", Size = 1000 } });
        this.torrentFileService.GetFiles(102).Returns(new List<TorrentFile> { new() { Id = 2, TorrentId = 102, Path = "file2.zip", Size = 1000 } });

        var completedCount = 0;
        var signal = new ManualResetEventSlim(false);
        this.eventAggregator.When(e => e.PublishEvent(Arg.Any<ArchiveExtractionCompletedEvent>())).Do(_ =>
        {
            if (Interlocked.Increment(ref completedCount) == 2)
            {
                signal.Set();
            }
        });

        customHandler.Handle(new TorrentDownloadCompletedEvent(torrent1));
        customHandler.Handle(new TorrentDownloadCompletedEvent(torrent2));

        var finished = signal.Wait(TimeSpan.FromSeconds(5));
        finished.Should().BeTrue();
        maxObservedConcurrency.Should().Be(1);
    }

    [Test]
    public async Task HandleAsync_WhenDiskSpaceBecomesInsufficientAfterAcquiringSemaphore_ReleasesSemaphoreAndPublishesFailedEvent()
    {
        this.configService.AutoExtractArchives.Returns(true);
        var torrent = new Torrent { Id = 201, Name = "Torrent.RaceCondition", SavePath = "/downloads/Torrent.RaceCondition" };
        var files = new List<TorrentFile>
        {
            new() { Id = 1, TorrentId = 201, Path = "archive.zip", Size = 100_000_000L },
        };

        this.torrentFileService.GetFiles(201).Returns(files);
        this.extractorService.IsArchiveFile("archive.zip").Returns(true);
        this.diskProvider.FileExists("/downloads/Torrent.RaceCondition/archive.zip").Returns(true);

        var callCount = 0;
        this.diskProvider.GetAvailableSpace("/downloads/Torrent.RaceCondition").Returns(_ =>
        {
            callCount++;
            return callCount == 1 ? 200_000_000L : 50_000_000L;
        });

        await this.handler.HandleAsync(new TorrentDownloadCompletedEvent(torrent));

        await this.extractorService.DidNotReceive().ExtractArchiveAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<IReadOnlyList<string>>(),
            Arg.Any<CancellationToken>());

        this.eventAggregator.Received(1).PublishEvent(Arg.Is<ArchiveExtractionFailedEvent>(e =>
            e.Torrent.Id == 201 &&
            e.ErrorMessage.Contains("after acquiring semaphore")));

        this.handler.ConcurrencySemaphore.CurrentCount.Should().Be(this.handler.ConcurrencyLimit);
    }
}
