# Local admission cost

Run `dotnet run -c Release --project Bench` on an idle machine outside the debugger.
The executable discards one warm-up pair, alternates order, and times a million
synchronous calls per sample with Stopwatch. Allocations come from
GetAllocatedBytesForCurrentThread. Both schedules start with 100 permits and
replenish at 50/s. The framework path uses TryReplenish and disposes each
AttemptAcquire lease with queueing disabled. The GCRA call uses local mode only.

One Windows run on Ryzen 7 9700X, .NET 10.0.11, OS build 26300

| Implementation | Six samples (ns/op) | Median ns/op | Bytes/op |
|---|---|---:|---:|
| Gatekeeper | 52.50, 52.25, 69.86, 59.75, 33.09, 31.86 | 52.375 | 0.000 |
| System.Threading.RateLimiting | 79.16, 90.57, 79.47, 60.97, 52.78, 51.92 | 70.07 | 40.000 |

Only 2–12 requests per measured million were admitted. Treat these as
single-thread saturation measurements. The implementations offer different
features and replenishment semantics. The framework exposes leases and
metadata. The custom path returns a delay. Both schedules persist between
samples and can refill while the other implementation runs. Tiered compilation
and background work (including Docker on this machine) may explain variation.
This run says little about end-to-end throughput, tail latency or Redis cost.
A follow-up experiment should vary offered load and concurrency, track accepted
and rejected latency separately, and repeat against a direct upstream baseline.
