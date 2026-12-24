using System.Net;
using FinanceOs.Infrastructure.Operations;

namespace FinanceOs.Tests;

public sealed class PublicNetworkTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.5")]
    [InlineData("172.17.0.1")] // the Docker host
    [InlineData("192.168.1.1")]
    [InlineData("100.100.100.100")] // Tailscale
    [InlineData("169.254.169.254")] // cloud metadata
    [InlineData("0.0.0.0")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("::ffff:192.168.1.1")]
    [InlineData("fe80::1")]
    [InlineData("fd7a:115c:a1e0::1")]
    [InlineData("64:ff9b::a00:1")]
    public void Addresses_inside_the_network_are_refused(string address) => Assert.False(PublicNetwork.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("172.32.0.1")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("::ffff:8.8.8.8")]
    public void Public_addresses_are_allowed(string address) => Assert.True(PublicNetwork.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task A_name_that_leads_back_to_this_server_is_never_connected()
    {
        using var handler = new SocketsHttpHandler { ConnectCallback = PublicNetwork.ConnectAsync };
        using var client = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("http://localhost:1/"), CancellationToken.None));
        Assert.Contains("public address", error.ToString(), StringComparison.Ordinal);
    }
}
