// Copyright (c) FeedItOut. All rights reserved.

using System;
using System.Reflection;

using Leecharr.Api.V1.System;
using NUnit.Framework;

namespace Leecharr.Core.Test.SystemServices;

[TestFixture]
public class SystemDatabaseStatementsTest
{
    [TestCase("", false)]
    [TestCase("SELECT 1", false)]
    [TestCase("SELECT 1;", false)]
    [TestCase("SELECT 1;   ", false)]
    [TestCase("SELECT 1; SELECT 2", true)]
    [TestCase(";SELECT 1", true)]
    [TestCase("SELECT 1;;", true)]
    [TestCase("SELECT 1 -- ; SELECT 2", false)]
    [TestCase("SELECT 1 -- comment\nSELECT 2", false)]
    [TestCase("SELECT 1 -- comment\n; SELECT 2", true)]
    [TestCase("SELECT 1 -- comment\r; SELECT 2", false)]
    [TestCase("SELECT 1 /* ; SELECT 2 */", false)]
    [TestCase("SELECT 1 /* ; SELECT 2 */ ; SELECT 3", true)]
    [TestCase("SELECT 1 /* * ; SELECT 2 **/", false)]
    [TestCase("SELECT 1 /* unterminated ; SELECT 2", false)]
    [TestCase("SELECT 1 /* ends *", false)]
    [TestCase("SELECT 1 /*/ ; SELECT 2", false)]
    [TestCase("SELECT 1 - 2", false)]
    [TestCase("SELECT 4 / 2", false)]
    [TestCase("SELECT 1 -", false)]
    [TestCase("SELECT 1 /", false)]
    [TestCase("SELECT '; SELECT 2'", false)]
    [TestCase("SELECT 'it''s; still text'", false)]
    [TestCase("SELECT 'it''s'; SELECT 2", true)]
    [TestCase("SELECT 'unterminated ; SELECT 2", false)]
    [TestCase("SELECT ''", false)]
    [TestCase("SELECT '''; SELECT 2", false)]
    [TestCase("SELECT \"; SELECT 2\"", false)]
    [TestCase("SELECT \"a\"\"; SELECT 2\"", false)]
    [TestCase("SELECT \"a\"\"\"; SELECT 2", true)]
    [TestCase("SELECT \"unterminated ; SELECT 2", false)]
    [TestCase("SELECT '\"'; SELECT 2", true)]
    [TestCase("SELECT \"'\"; SELECT 2", true)]
    [TestCase("SELECT '--'; SELECT 2", true)]
    [TestCase("SELECT '/*'; SELECT 2", true)]
    [TestCase("SELECT \"--\"; SELECT 2", true)]
    [TestCase("SELECT \"/*\"; SELECT 2", true)]
    [TestCase("SELECT '\"--'", false)]
    [TestCase("SELECT 1 -- ' \n; SELECT 2", true)]
    [TestCase("SELECT 1 /* ' */ ; SELECT 2", true)]
    [TestCase("SELECT 1 \0; SELECT 2", true)]
    public void DetectsMultipleStatements(string query, bool expected)
    {
        var actual = GetMethod().Invoke(null, new object[] { query });
        Assert.That(actual, Is.EqualTo(expected));
    }

    [Test]
    public void NullInputThrows()
    {
        var ex = Assert.Throws<TargetInvocationException>(() => GetMethod().Invoke(null, new object[] { null }));
        Assert.That(ex.InnerException, Is.InstanceOf<NullReferenceException>());
    }

    private static MethodInfo GetMethod()
    {
        var method = typeof(SystemDatabaseController).GetMethod(
            "ContainsMultipleStatements",
            BindingFlags.NonPublic | BindingFlags.Static);
        Assert.That(method, Is.Not.Null);
        return method;
    }
}
