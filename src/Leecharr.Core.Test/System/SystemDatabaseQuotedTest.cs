// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Reflection;

using Leecharr.Api.V1.System;
using NUnit.Framework;

namespace Leecharr.Core.Test.SystemServices;

[TestFixture]
public class SystemDatabaseQuotedTest
{
    public static object[] Cases =>
        new object[]
        {
            new object[] { "x = ''tail", 4, '\'', true, 6 },
            new object[] { "x = 'abc'tail", 4, '\'', true, 9 },
            new object[] { "x = 'abc'", 4, '\'', true, 9 },
            new object[] { "x = '", 4, '\'', false, 4 },
            new object[] { "x = 'abc", 4, '\'', false, 4 },
            new object[] { "x = \"\"tail", 4, '"', true, 6 },
            new object[] { "x = \"abc\"tail", 4, '"', true, 9 },
            new object[] { "x = \"abc\"", 4, '"', true, 9 },
            new object[] { "x = \"", 4, '"', false, 4 },
            new object[] { "x = \"abc", 4, '"', false, 4 },
            new object[] { "x = ``tail", 4, '`', true, 6 },
            new object[] { "x = `abc`tail", 4, '`', true, 9 },
            new object[] { "x = `abc`", 4, '`', true, 9 },
            new object[] { "x = `", 4, '`', false, 4 },
            new object[] { "x = `abc", 4, '`', false, 4 },
            new object[] { "x = []tail", 4, ']', true, 6 },
            new object[] { "x = [abc]tail", 4, ']', true, 9 },
            new object[] { "x = [abc]", 4, ']', true, 9 },
            new object[] { "x = [", 4, ']', false, 4 },
            new object[] { "x = [abc", 4, ']', false, 4 },
            new object[] { "x = 'a''b'tail", 4, '\'', true, 10 },
            new object[] { "x = ''''''tail", 4, '\'', true, 10 },
            new object[] { "x = 'abc''", 4, '\'', false, 4 },
            new object[] { "x = 'a\\'b'", 4, '\'', true, 8 },
            new object[] { "x = 'abc\\", 4, '\'', false, 4 },
            new object[] { "x = \"a\"\"b\"tail", 4, '"', true, 10 },
            new object[] { "x = \"\"\"\"\"\"tail", 4, '"', true, 10 },
            new object[] { "x = \"abc\"\"", 4, '"', false, 4 },
            new object[] { "x = \"a\\\"b\"", 4, '"', true, 8 },
            new object[] { "x = \"abc\\", 4, '"', false, 4 },
            new object[] { "x = `a``b`tail", 4, '`', true, 10 },
            new object[] { "x = ``````tail", 4, '`', true, 10 },
            new object[] { "x = `abc``", 4, '`', false, 4 },
            new object[] { "x = `a\\`b`", 4, '`', true, 8 },
            new object[] { "x = `abc\\", 4, '`', false, 4 },
            new object[] { "x = [a]]tail", 4, ']', true, 7 },
            new object[] { "x = [a\"'b]tail", 4, ']', true, 10 },
            new object[] { "x = \"a']b\"tail", 4, '"', true, 10 },
            new object[] { "x = \"a\0b\"", 4, '"', true, 9 },
        };

    [TestCaseSource(nameof(Cases))]
    public void ConsumesQuotedText(string sql, int index, char closer, bool expected, int expectedNext)
    {
        var args = new object[] { sql, index, closer, -1 };
        var actual = GetMethod().Invoke(null, args);
        Assert.That(actual, Is.EqualTo(expected));
        Assert.That(args[3], Is.EqualTo(expectedNext));
    }

    [TestCase(-1)]
    [TestCase(3)]
    public void InvalidStartThrows(int index)
    {
        var args = new object[] { "abc", index, '"', -1 };
        var ex = Assert.Throws<TargetInvocationException>(() => GetMethod().Invoke(null, args));
        Assert.That(ex.InnerException, Is.InstanceOf<IndexOutOfRangeException>());
    }

    [Test]
    public void NullInputThrows()
    {
        var args = new object[] { null, 0, '"', -1 };
        var ex = Assert.Throws<TargetInvocationException>(() => GetMethod().Invoke(null, args));
        Assert.That(ex.InnerException, Is.InstanceOf<NullReferenceException>());
    }

    private static MethodInfo GetMethod()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "TryConsumeQuoted",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        return method;
    }
}
