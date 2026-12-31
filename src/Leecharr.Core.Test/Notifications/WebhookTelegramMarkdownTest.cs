// Copyright (c) FeedItOut. All rights reserved.

using NUnit.Framework;
using NzbDrone.Core.Notifications;

namespace Leecharr.Core.Test.Notifications;

[TestFixture]
public class WebhookTelegramMarkdownTest
{
    [Test]
    public void EscapesAtStart()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("\\_start");
        Assert.That(actual, Is.EqualTo("_start"));
    }

    [Test]
    public void EscapesInMiddle()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("mid\\*dle");
        Assert.That(actual, Is.EqualTo("mid*dle"));
    }

    [Test]
    public void EscapesAtEnd()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("end\\.");
        Assert.That(actual, Is.EqualTo("end."));
    }

    [Test]
    public void PreservesTrailingBackslash()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("end\\");
        Assert.That(actual, Is.EqualTo("end\\"));
    }

    [Test]
    public void PreservesSingleBackslash()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("\\");
        Assert.That(actual, Is.EqualTo("\\"));
    }

    [Test]
    public void HandlesConsecutiveEscapes()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("\\\\\\_\\[x\\\\");
        Assert.That(actual, Is.EqualTo("\\_[x\\"));
    }

    [Test]
    public void HandlesThreeTrailingBackslashes()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("a\\\\\\");
        Assert.That(actual, Is.EqualTo("a\\\\"));
    }

    [Test]
    public void PreservesPlainText()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("plain text");
        Assert.That(actual, Is.EqualTo("plain text"));
    }

    [Test]
    public void HandlesNull()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown(null);
        Assert.That(actual, Is.EqualTo(""));
    }

    [Test]
    public void HandlesEmpty()
    {
        var actual = WebhookDispatcher.UnescapeTelegramMarkdown("");
        Assert.That(actual, Is.EqualTo(""));
    }
}
