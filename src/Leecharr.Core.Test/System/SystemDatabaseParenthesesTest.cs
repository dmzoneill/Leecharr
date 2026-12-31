// Copyright (c) FeedItOut. All rights reserved.

using System.Reflection;

using Leecharr.Api.V1.System;
using NUnit.Framework;

namespace Leecharr.Core.Test.SystemServices;

[TestFixture]
public class SystemDatabaseParenthesesTest
{
    [Test]
    public void IgnoresParenthesesInSingleQuotes()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "('a)')tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(6));
    }

    [Test]
    public void HandlesEscapedSingleQuotes()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "('a'')x')tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(9));
    }

    [Test]
    public void StartsStringEndsAndReopens()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "('a' + 'b')tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(11));
    }

    [Test]
    public void IgnoresParenthesesInDoubleQuotes()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(\"a)\")tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(6));
    }

    [Test]
    public void HandlesEscapedDoubleQuotes()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(\"a\"\")x\")tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(9));
    }

    [Test]
    public void StartsDoubleQuotesEndsAndReopens()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(\"a\" + \"b\")tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(11));
    }

    [Test]
    public void IgnoresParenthesesInBrackets()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "([a)'b])tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(8));
    }

    [Test]
    public void IgnoresParenthesesInBackticks()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "( `a)`)tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(7));
    }

    [Test]
    public void HandlesEscapedBackticks()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(`a``)`)tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(8));
    }

    [Test]
    public void HandlesNestedParentheses()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "((a)(b))tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(8));
    }

    [Test]
    public void StartsAtNonzeroIndex()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "abc ((x)) tail", 4, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(9));
    }

    [Test]
    public void TreatsCommentsAsOrdinaryCharacters()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(-- )tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(5));
    }

    [Test]
    public void TreatsBlockCommentsAsOrdinaryCharacters()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(/* ) */)tail", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(true));
        Assert.That(args[2], Is.EqualTo(5));
    }

    [Test]
    public void EndsInsideSingleQuote()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "('abc", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void EndsAfterEscapedSingleQuote()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "('abc''", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void EndsInsideDoubleQuote()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(\"abc", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void EndsAfterEscapedDoubleQuote()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(\"abc\"\"", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void EndsInsideBracket()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "([abc", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void EndsInsideBacktick()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(`abc", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void EndsAfterEscapedBacktick()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "(`abc``", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void EndsWithUnbalancedParentheses()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "((abc)", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void ReturnsFalseWhenNotOpeningParenthesis()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "abc", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }

    [Test]
    public void ReturnsFalseAtEndOfInput()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TrySkipBalancedParentheses",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        var args = new object[] { "", 0, -1 };
        var actual = method.Invoke(null, args);
        Assert.That(actual, Is.EqualTo(false));
        Assert.That(args[2], Is.EqualTo(0));
    }
}
