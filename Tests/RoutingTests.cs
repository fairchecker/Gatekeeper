using Gatekeeper;

public class RoutingTests
{
    readonly string[] origins = ["http://a", "http://b"];

    [Fact]
    public void LongestSegmentWins()
    {
        var s = new Snapshot(1, [new("/api", origins), new("/api/v2", origins)], origins);
        Assert.Null(s.Match("/apiary"));
        Assert.Equal("/api/v2", s.Match("/API/v2/orders")!.Rule.Prefix);
        Assert.Throws<ArgumentException>(() => new Snapshot(2, [new("/", ["http://other"])], origins));
    }

    [Theory]
    [InlineData("least-active")]
    [InlineData("round-robin")]
    public void ConcurrentReservationsBalance(string policy)
    {
        var pool = new Pool(new("/", origins, policy));
        Parallel.For(0, 10000, i => Assert.NotNull(pool.Acquire()));
        Assert.All(pool.Targets, t => Assert.Equal(5000, t.Active));
    }

    [Fact]
    public void OnlyProbeCanReopenTraffic()
    {
        var pool = new Pool(new("/", origins, "least-active"));
        var a = pool.Acquire()!;
        var b = pool.Acquire()!;
        pool.Release(a, true);
        for (int i = 0; i < 3; i++)
        {
            Assert.Same(a, pool.Acquire());
            pool.Release(a, false);
        }
        Assert.Null(pool.Acquire(b));
        pool.Probe(a, true);
        Assert.Same(a, pool.Acquire());
    }
}
