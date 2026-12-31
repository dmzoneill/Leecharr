// Copyright (c) FeedItOut. All rights reserved.

using System;

using NUnit.Framework;
using NzbDrone.Core.MediaInspection;

namespace Leecharr.Core.Test.MediaInspection;

[TestFixture]
public class TagLibNalLoopsTest
{
    [Test]
    public void RemovesEmulationPreventionByte()
    {
        var data = Convert.FromHexString("09010000030109");
        var actual = TagLibInspectorProvider.UnescapeNalUnit(data, 1, 5);
        Assert.That(actual, Is.EqualTo(Convert.FromHexString("01000001")));
    }

    [Test]
    public void CopiesOrdinaryBytes()
    {
        var data = Convert.FromHexString("090102030409");
        var actual = TagLibInspectorProvider.UnescapeNalUnit(data, 1, 4);
        Assert.That(actual, Is.EqualTo(Convert.FromHexString("01020304")));
    }

    [Test]
    public void RemovesConsecutiveEmulationPreventionBytes()
    {
        var data = Convert.FromHexString("090000030000030209");
        var actual = TagLibInspectorProvider.UnescapeNalUnit(data, 1, 7);
        Assert.That(actual, Is.EqualTo(Convert.FromHexString("0000000002")));
    }

    [Test]
    public void PreservesTwoTrailingZeroBytes()
    {
        var data = Convert.FromHexString("090102000009");
        var actual = TagLibInspectorProvider.UnescapeNalUnit(data, 1, 4);
        Assert.That(actual, Is.EqualTo(Convert.FromHexString("01020000")));
    }

    [Test]
    public void PreservesSingleTrailingZeroByte()
    {
        var data = Convert.FromHexString("0901020009");
        var actual = TagLibInspectorProvider.UnescapeNalUnit(data, 1, 3);
        Assert.That(actual, Is.EqualTo(Convert.FromHexString("010200")));
    }

    [Test]
    public void PreservesZerosFollowedByOtherByte()
    {
        var data = Convert.FromHexString("09000004000309");
        var actual = TagLibInspectorProvider.UnescapeNalUnit(data, 1, 5);
        Assert.That(actual, Is.EqualTo(Convert.FromHexString("0000040003")));
    }

    [Test]
    public void UnescapeReturnsEmptyForInvalidInput()
    {
        Assert.That(TagLibInspectorProvider.UnescapeNalUnit(Array.Empty<byte>(), 0, 0), Is.Empty);
        Assert.That(TagLibInspectorProvider.UnescapeNalUnit(Convert.FromHexString("0102"), 1, 2), Is.Empty);
    }

    [Test]
    public void FindsHevcHdrInThreeByteStartCode()
    {
        var data = Convert.FromHexString("09090000014E010403B5003C09");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 11);
        Assert.That(actual, Is.EqualTo(true));
    }

    [Test]
    public void FindsHevcSuffixHdrInFourByteStartCode()
    {
        var data = Convert.FromHexString("09090000000150010403B5003C09");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 12);
        Assert.That(actual, Is.EqualTo(true));
    }

    [Test]
    public void FindsAvcHdrInThreeByteStartCode()
    {
        var data = Convert.FromHexString("0909000001060403B5003C09");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 10);
        Assert.That(actual, Is.EqualTo(true));
    }

    [Test]
    public void FindsAvcHdrInFourByteStartCode()
    {
        var data = Convert.FromHexString("090900000001060403B5003C09");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 11);
        Assert.That(actual, Is.EqualTo(true));
    }

    [Test]
    public void SkipsHevcUnitAndFindsFollowingAvcUnit()
    {
        var data = Convert.FromHexString("09090000014E01050111000001060403B5003C");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 17);
        Assert.That(actual, Is.EqualTo(true));
    }

    [Test]
    public void SkipsAvcUnitAndFindsFollowingHevcUnit()
    {
        var data = Convert.FromHexString("090900000106050111000000014E010403B5003C");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 18);
        Assert.That(actual, Is.EqualTo(true));
    }

    [Test]
    public void SkipsOrdinaryUnitAndFindsLaterHdr()
    {
        var data = Convert.FromHexString("090907080000010201020000014E010403B5003C");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 18);
        Assert.That(actual, Is.EqualTo(true));
    }

    [Test]
    public void DoesNotReadHdrBeyondHevcBoundary()
    {
        var data = Convert.FromHexString("09090000014E0104030000010201B5003C09");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 16);
        Assert.That(actual, Is.EqualTo(false));
    }

    [Test]
    public void DoesNotReadHdrBeyondAvcBoundary()
    {
        var data = Convert.FromHexString("0909000001060403000000010201B5003C09");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 16);
        Assert.That(actual, Is.EqualTo(false));
    }

    [Test]
    public void ReturnsFalseForHevcUnitWithoutMetadata()
    {
        var data = Convert.FromHexString("09090000014E0109090909");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 9);
        Assert.That(actual, Is.EqualTo(false));
    }

    [Test]
    public void ReturnsFalseForAvcUnitWithoutMetadata()
    {
        var data = Convert.FromHexString("09090000010609090909");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 8);
        Assert.That(actual, Is.EqualTo(false));
    }

    [Test]
    public void ReturnsFalseWithoutStartCode()
    {
        var data = Convert.FromHexString("0909010203040506070809");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 9);
        Assert.That(actual, Is.EqualTo(false));
    }

    [Test]
    public void ReturnsFalseForShortHevcUnit()
    {
        var data = Convert.FromHexString("09090000014E0104000000014E01");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 12);
        Assert.That(actual, Is.EqualTo(false));
    }

    [Test]
    public void ReturnsFalseForInputNearEnd()
    {
        var data = Convert.FromHexString("0909010203040000014E01");
        var actual = TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 2, 9);
        Assert.That(actual, Is.EqualTo(false));
    }

    [Test]
    public void ScanReturnsFalseForShortInput()
    {
        var data = Convert.FromHexString("0000014E");
        Assert.That(TagLibInspectorProvider.ScanBufferForHdr10PlusSei(data, 0, data.Length), Is.False);
    }
}
