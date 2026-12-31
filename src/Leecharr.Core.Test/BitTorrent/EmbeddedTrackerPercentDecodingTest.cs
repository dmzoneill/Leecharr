// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Reflection;

using Leecharr.Api.V1.Tracker;
using NUnit.Framework;

namespace Leecharr.Core.Test.BitTorrent;

[TestFixture]
public class EmbeddedTrackerPercentDecodingTest
{
    [Test]
    public void DecodesValidPercentEncodedBytes()
    {
        var actual = Decode("%00%20%41%7E");
        Assert.That(actual, Is.TypeOf<byte[]>().And.EqualTo(Convert.FromHexString("0020417E")));
    }

    [Test]
    public void PreservesTruncatedPercentAtEnd()
    {
        var actual = Decode("abc%");
        Assert.That(actual, Is.TypeOf<byte[]>().And.EqualTo(Convert.FromHexString("61626325")));
    }

    [Test]
    public void PreservesSingleHexDigitAtEnd()
    {
        var actual = Decode("abc%4");
        Assert.That(actual, Is.TypeOf<byte[]>().And.EqualTo(Convert.FromHexString("6162632534")));
    }

    [Test]
    public void PreservesInvalidHex()
    {
        var actual = Decode("%ZZ%4G%G4%%41");
        Assert.That(actual, Is.TypeOf<byte[]>().And.EqualTo(Convert.FromHexString("255A5A2534472547342541")));
    }

    [Test]
    public void DecodesLowercaseHex()
    {
        var actual = Decode("%ab%cd%ef");
        Assert.That(actual, Is.TypeOf<byte[]>().And.EqualTo(Convert.FromHexString("ABCDEF")));
    }

    [Test]
    public void DecodesUppercaseHex()
    {
        var actual = Decode("%AB%CD%EF");
        Assert.That(actual, Is.TypeOf<byte[]>().And.EqualTo(Convert.FromHexString("ABCDEF")));
    }

    [Test]
    public void PreservesPlainBytes()
    {
        var actual = Decode("plain+text 123");
        Assert.That(actual, Is.TypeOf<byte[]>().And.EqualTo(Convert.FromHexString("706C61696E2B7465787420313233")));
    }

    [Test]
    public void ReturnsEmptyForEmptyInput()
    {
        var actual = Decode("");
        Assert.That(actual, Is.TypeOf<byte[]>().And.EqualTo(Convert.FromHexString("")));
    }

    private static object Decode(string input)
    {
        var method = typeof(EmbeddedTrackerController).GetMethod(
            "ParseRawUrlBytes",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        return method.Invoke(null, new object[] { input });
    }
}
