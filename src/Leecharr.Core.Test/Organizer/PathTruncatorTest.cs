// Copyright (c) FeedItOut. All rights reserved.

using System.Linq;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using NzbDrone.Core.Organizer;

namespace Leecharr.Core.Test.Organizer;

[TestFixture]
public class PathTruncatorTest
{
    private PathTruncator truncator = null!;

    [SetUp]
    public void SetUp()
    {
        this.truncator = new PathTruncator();
    }

    [Test]
    public void TruncateFileName_WhenWithinByteLimit_ReturnsUnchanged()
    {
        var fileName = "A Great Show - S01E01 - Pilot [1080p].mkv";
        var result = this.truncator.TruncateFileName(fileName, 255);
        result.Should().Be(fileName);
    }

    [Test]
    public void TruncateFileName_WhenExceedsMaxBytes_PreservesExtensionAndTruncates()
    {
        var longTitle = new string('a', 300);
        var fileName = $"{longTitle}.mkv";

        var result = this.truncator.TruncateFileName(fileName, 255);

        Encoding.UTF8.GetByteCount(result).Should().BeLessThanOrEqualTo(255);
        result.Should().EndWith(".mkv");
    }

    [Test]
    public void TruncateFileName_StructuredEpisode_PreservesPrefixAndSuffixWhileShorteningTitle()
    {
        var prefix = "Super Long Show Name - S01E01 - ";
        var longEpisodeTitle = new string('b', 240);
        var suffix = " [WEBDL-1080p x264 DTS-HD-FLUX]";
        var ext = ".mkv";

        var original = $"{prefix}{longEpisodeTitle}{suffix}{ext}";
        var result = this.truncator.TruncateFileName(original, 100);

        Encoding.UTF8.GetByteCount(result).Should().BeLessThanOrEqualTo(100);
        result.Should().StartWith("Super Long Show Name - S01E01 - ");
        result.Should().EndWith("[WEBDL-1080p x264 DTS-HD-FLUX].mkv");
    }

    [Test]
    public void TruncateFileName_MultiByteCharacters_DoesNotSplitUtf8Bytes()
    {
        // 3-byte UTF-8 Japanese characters: こんにちは (15 bytes)
        var japaneseChars = string.Concat(Enumerable.Repeat("こんにちは", 20)); // 300 bytes
        var fileName = $"{japaneseChars}.mp4";

        var result = this.truncator.TruncateFileName(fileName, 50);

        Encoding.UTF8.GetByteCount(result).Should().BeLessThanOrEqualTo(50);
        result.Should().EndWith(".mp4");
        // Verify valid UTF-8 string round-trip
        var bytes = Encoding.UTF8.GetBytes(result);
        var decoded = Encoding.UTF8.GetString(bytes);
        decoded.Should().Be(result);
    }

    [Test]
    public void TruncateFolderName_ExceedingBytes_TruncatesCleanly()
    {
        var longFolder = new string('f', 300);
        var result = this.truncator.TruncateFolderName(longFolder, 100);

        Encoding.UTF8.GetByteCount(result).Should().BeLessThanOrEqualTo(100);
    }

    [Test]
    public void TruncatePath_WhenPathExceedsMaxChars_TruncatesFileNamePreservingStructure()
    {
        var path = "/media/tv/Long Series Name/" + new string('e', 200) + ".mkv";
        var result = this.truncator.TruncatePath(path, maxPathChars: 80, maxComponentBytes: 255);

        result.Length.Should().BeLessThanOrEqualTo(80);
        result.Should().StartWith("/media/tv/Long Series Name/");
        result.Should().EndWith(".mkv");
    }

    [Test]
    public void TruncatePath_WhenShortDirectoriesHitFloor_StillRespectsMaxPathChars()
    {
        var path = "abcd/abcd/abcd/abcd/ab.mkv";
        var result = this.truncator.TruncatePath(path, maxPathChars: 20, maxComponentBytes: 255);

        result.Length.Should().BeLessThanOrEqualTo(20);
        result.Should().EndWith(".mkv");
    }

    [Test]
    public void TruncatePath_WhenCutFallsOnSurrogatePair_DoesNotLeaveUnpairedSurrogate()
    {
        var emoji = char.ConvertFromUtf32(0x1F600);
        var path = new string('a', 10) + emoji + ".mkv";

        var result = this.truncator.TruncatePath(path, maxPathChars: 15);

        result.Length.Should().BeLessThanOrEqualTo(15);
        ContainsUnpairedSurrogate(result).Should().BeFalse();
        result.Should().EndWith(".mkv");
    }

    [TestCase(1, 0)]
    [TestCase(2, 0)]
    [TestCase(3, 0)]
    [TestCase(4, 1)]
    [TestCase(5, 1)]
    [TestCase(6, 1)]
    [TestCase(7, 1)]
    [TestCase(8, 2)]
    [TestCase(9, 3)]
    public void TruncateUtf8_LeadingSurrogatePairs_KeepsOnlyCompletePairs(int maxBytes, int expectedCharacters)
    {
        var emoji = char.ConvertFromUtf32(0x1F600);
        var other = char.ConvertFromUtf32(0x1F680);
        var parts = new[] { emoji, other, "a", "z" };
        var text = string.Concat(parts);

        var result = PathTruncator.TruncateUtf8(text, maxBytes);

        result.Should().Be(string.Concat(parts.Take(expectedCharacters)));
        ContainsUnpairedSurrogate(result).Should().BeFalse();
    }

    [TestCase(0, 0)]
    [TestCase(1, 1)]
    [TestCase(2, 1)]
    [TestCase(3, 1)]
    [TestCase(4, 1)]
    [TestCase(5, 2)]
    [TestCase(6, 2)]
    [TestCase(7, 2)]
    [TestCase(8, 2)]
    [TestCase(9, 3)]
    [TestCase(10, 3)]
    public void TruncateUtf8_AtByteBoundaries_KeepsCompleteCharacters(int maxBytes, int expectedCharacters)
    {
        var parts = new[]
        {
            "a",
            char.ConvertFromUtf32(0x1F600),
            char.ConvertFromUtf32(0x1F680)
        };
        var text = string.Concat(parts);

        var result = PathTruncator.TruncateUtf8(text, maxBytes);

        result.Should().Be(string.Concat(parts.Take(expectedCharacters)));
        ContainsUnpairedSurrogate(result).Should().BeFalse();
    }

    [Test]
    public void TruncateUtf8_UnpairedSurrogates_PreservesExistingCharacterHandling()
    {
        var high = new string('\uD83D', 1);
        var low = new string('\uDE00', 1);
        var text = "a" + low + "b" + high + "c" + high;
        var replacementBytes = Encoding.UTF8.GetByteCount(low);

        PathTruncator.TruncateUtf8(text, 1 + replacementBytes).Should().Be("a" + low);
        PathTruncator.TruncateUtf8(text, 2 + replacementBytes).Should().Be("a" + low + "b");
        PathTruncator.TruncateUtf8(text, 2 + (2 * replacementBytes)).Should().Be("a" + low + "b" + high);
        PathTruncator.TruncateUtf8(text, 3 + (2 * replacementBytes)).Should().Be("a" + low + "b" + high + "c");
        PathTruncator.TruncateUtf8(text, Encoding.UTF8.GetByteCount(text)).Should().Be(text);
    }

    private static bool ContainsUnpairedSurrogate(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]))
            {
                if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1]))
                {
                    return true;
                }

                i++;
            }
            else if (char.IsLowSurrogate(text[i]))
            {
                return true;
            }
        }

        return false;
    }
}
