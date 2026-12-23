using System.Diagnostics;

namespace Gatekeeper;

public sealed class Telemetry
{
    private long count, elapsed, denied, failed;
    public async Task Measure(HttpContext context, RequestDelegate next)
    {
        long start = Stopwatch.GetTimestamp();
        try { await next(context); }
        finally
        {
            Interlocked.Increment(ref count);
            Interlocked.Add(ref elapsed, Stopwatch.GetElapsedTime(start).Ticks);
            if (context.Response.StatusCode == 429) Interlocked.Increment(ref denied);
            if (context.Response.StatusCode >= 500) Interlocked.Increment(ref failed);
        }
    }

    public string Export() => FormattableString.Invariant($"""
        gatekeeper_requests_total {Interlocked.Read(ref count)}
        gatekeeper_duration_seconds_total {Interlocked.Read(ref elapsed) / 10000000d}
        gatekeeper_limited_total {Interlocked.Read(ref denied)}
        gatekeeper_errors_total {Interlocked.Read(ref failed)}

        """);
}
