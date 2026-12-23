using System.Diagnostics;
using System.Threading.RateLimiting;
using Gatekeeper;

const int N = 1_000_000;
var local = new Quota(null, 100, 20000);
using var standard = new TokenBucketRateLimiter(new()
{
    TokenLimit = 100, TokensPerPeriod = 1, ReplenishmentPeriod = TimeSpan.FromMilliseconds(20),
    AutoReplenishment = false, QueueLimit = 0
});

bool Framework()
{
    standard.TryReplenish();
    using var lease = standard.AttemptAcquire();
    return lease.IsAcquired;
}

bool Custom() => local.Delay().Result == 0;

Console.WriteLine($"{Environment.Version} {System.Runtime.InteropServices.RuntimeInformation.OSDescription}");
Console.WriteLine("trial,implementation,ns/op,bytes/op,granted");
for (int i = 0; i <= 6; i++)
{
    if (i % 2 == 0) Run(i, "GCRA", Custom);
    Run(i, "Framework", Framework);
    if (i % 2 != 0) Run(i, "GCRA", Custom);
}

static void Run(int trial, string name, Func<bool> acquire)
{
    int granted = 0;
    long bytes = GC.GetAllocatedBytesForCurrentThread();
    var start = Stopwatch.GetTimestamp();
    for (int n = 0; n < N; n++) if (acquire()) granted++;
    var elapsed = Stopwatch.GetElapsedTime(start);
    bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
    if (trial > 0)
        Console.WriteLine(FormattableString.Invariant($"{trial},{name},{elapsed.TotalNanoseconds/N:F2},{(double)bytes/N:F3},{granted}"));
}
