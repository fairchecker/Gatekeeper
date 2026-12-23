using Gatekeeper;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Http;

public class RevisionTests
{
    [Fact]
    public async Task LosingWriterCannotReplacePublishedConfiguration()
    {
        string[] allowed = ["http://blue"];
        using var routes = new Routes(allowed, null, NullLogger<Routes>.Instance);
        var original = routes.Current;
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            Task.Run(() => routes.Publish(new(0, [new("/v" + i, allowed)]), default))));
        Assert.Single(results, r => ((IStatusCodeHttpResult)r).StatusCode == 200);
        Assert.Equal(1, routes.Current.Version);
        Assert.NotNull(original.Match("/api/orders"));
        Assert.Null(routes.Current.Match("/api/orders"));
    }

    [Theory]
    [InlineData("/path/")]
    [InlineData("/a/../b")]
    [InlineData("/a//b")]
    [InlineData("relative")]
    public void RejectAmbiguousPrefixes(string prefix)
    {
        string[] allowed = ["http://blue"];
        Assert.Throws<ArgumentException>(() => new Snapshot(1, [new(prefix, allowed)], allowed));
    }
}
