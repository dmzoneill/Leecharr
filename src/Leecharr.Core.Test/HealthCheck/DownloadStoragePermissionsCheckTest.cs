using System.Threading.Tasks;
using FluentAssertions;
using NSubstitute;
using NUnit.Framework;
using NzbDrone.Core.Configuration;
using NzbDrone.Core.HealthCheck;
using NzbDrone.Core.HealthCheck.Checks;

namespace Leecharr.Core.Test.HealthCheck;

[TestFixture]
public class DownloadStoragePermissionsCheckTest
{
    [Test]
    public async Task CheckAsync_ReturnsOk_WhenDownloadPathsAreWritable()
    {
        var config = Substitute.For<IConfigService>();
        config.DownloadDir.Returns("/downloads");
        config.IncompleteDownloadDir.Returns("/downloads/incomplete");

        var check = new DownloadStoragePermissionsCheck(config, _ => true);

        var result = await check.CheckAsync();

        result.Type.Should().Be(HealthCheckResultType.Ok);
        result.Source.Should().Be("DownloadStoragePermissions");
    }

    [Test]
    public async Task CheckAsync_ReturnsError_WhenDownloadPathIsNotWritable()
    {
        var config = Substitute.For<IConfigService>();
        config.DownloadDir.Returns("/downloads");
        config.IncompleteDownloadDir.Returns("/downloads/incomplete");

        var check = new DownloadStoragePermissionsCheck(config, path => path != "/downloads");

        var result = await check.CheckAsync();

        result.Type.Should().Be(HealthCheckResultType.Error);
        result.Message.Should().Contain("/downloads");
        result.Message.Should().Contain("volume permissions");
    }
}
