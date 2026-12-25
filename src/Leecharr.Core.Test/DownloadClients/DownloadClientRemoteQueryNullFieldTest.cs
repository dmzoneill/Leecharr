using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Leecharr.Api.V1.DownloadClients;
using NUnit.Framework;
using NzbDrone.Core.DownloadClients;

namespace Leecharr.Core.Test.DownloadClientsTests;

[TestFixture]
public class DownloadClientRemoteQueryNullFieldTest
{
    private static async Task<DownloadClientRemoteItem> QuerySingleAsync(string clientType, string json)
    {
        var handler = new NullFieldHttpMessageHandler(json);
        using var http = new HttpClient(handler);
        var client = new DownloadClientDefinition
        {
            Id = 1,
            Name = clientType,
            ClientType = clientType,
            Host = "127.0.0.1",
            Port = 8080,
        };

        var items = await DownloadClientRemoteQuery.QueryRemoteClientItemsAsync(client, http);
        items.Should().HaveCount(1);
        return items[0];
    }

    private static string QBit(string fields) => "[{" + fields + "}]";

    private static string Transmission(string fields) =>
        "{\"result\":\"success\",\"arguments\":{\"torrents\":[{" + fields + "}]}}";

    private static string Deluge(string fields) =>
        "{\"result\":{\"3333333333333333333333333333333333333333\":{" + fields + "}}}";

    [TestCase("\"hash\":null", "")]
    [TestCase("", "")]
    [TestCase("\"hash\":\"abc123\"", "abc123")]
    public async Task QBittorrent_hash_null_or_missing_maps_to_empty(string fields, string expected)
    {
        var item = await QuerySingleAsync("qBittorrent", QBit(fields));
        item.InfoHash.Should().Be(expected);
    }

    [TestCase("\"name\":null", "")]
    [TestCase("", "")]
    [TestCase("\"name\":\"Some Torrent\"", "Some Torrent")]
    public async Task QBittorrent_name_null_or_missing_maps_to_empty(string fields, string expected)
    {
        var item = await QuerySingleAsync("qBittorrent", QBit(fields));
        item.Name.Should().Be(expected);
    }

    [TestCase("\"state\":null", "unknown")]
    [TestCase("", "unknown")]
    [TestCase("\"state\":\"downloading\"", "downloading")]
    public async Task QBittorrent_state_null_or_missing_maps_to_unknown(string fields, string expected)
    {
        var item = await QuerySingleAsync("qBittorrent", QBit(fields));
        item.State.Should().Be(expected);
    }

    [TestCase("\"hashString\":null", "")]
    [TestCase("", "")]
    [TestCase("\"hashString\":\"abc123\"", "abc123")]
    public async Task Transmission_hash_null_or_missing_maps_to_empty(string fields, string expected)
    {
        var item = await QuerySingleAsync("Transmission", Transmission(fields));
        item.InfoHash.Should().Be(expected);
    }

    [TestCase("\"name\":null", "")]
    [TestCase("", "")]
    [TestCase("\"name\":\"Some Torrent\"", "Some Torrent")]
    public async Task Transmission_name_null_or_missing_maps_to_empty(string fields, string expected)
    {
        var item = await QuerySingleAsync("Transmission", Transmission(fields));
        item.Name.Should().Be(expected);
    }

    [TestCase("\"name\":null", "")]
    [TestCase("", "")]
    [TestCase("\"name\":\"Some Torrent\"", "Some Torrent")]
    public async Task Deluge_name_null_or_missing_maps_to_empty(string fields, string expected)
    {
        var item = await QuerySingleAsync("Deluge", Deluge(fields));
        item.Name.Should().Be(expected);
    }

    [TestCase("\"state\":null", "unknown")]
    [TestCase("", "unknown")]
    [TestCase("\"state\":\"Seeding\"", "Seeding")]
    public async Task Deluge_state_null_or_missing_maps_to_unknown(string fields, string expected)
    {
        var item = await QuerySingleAsync("Deluge", Deluge(fields));
        item.State.Should().Be(expected);
    }

    private sealed class NullFieldHttpMessageHandler : HttpMessageHandler
    {
        private readonly string json;

        public NullFieldHttpMessageHandler(string json)
        {
            this.json = json;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(this.json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
