# Interview rehearsal

Start with a live request and trace it through Program.cs, Admission.cs,
Routing.cs and Proxy.cs. Then change the policy on one replica and read it
from the other. Use these questions to check whether you can defend the design.

**Why use YARP?** HTTP streaming involves cancellation, backpressure, connection
reuse and hop-by-hop headers. The low-level forwarder handles those mechanics.
The gateway chooses the destination, owns its lifecycle and limits retries.
A buffered proxy would tie memory consumption to payload size.

**Why a lock when Interlocked exists?** Two callers can independently read the
same minimum even if every counter increment is atomic. The lock makes selection
and reservation one decision. Interlocked is sufficient for standalone counters
and conditional reference replacement. Volatile.Read gives readers visibility
of a published snapshot. Arrays are treated as immutable by convention.

**Show a GCRA example.** For two permits per second and burst two, I is
500 ms. At time zero the first two requests advance T to 500 and 1000.
The third needs 500 ms. A rejected call at 499 ms still waits only 1 ms.
A Redis GET followed by SET would allow two nodes to spend the same capacity.
Lua serializes the update. Keep scripts short because they block other work.

**What can go wrong with async code?** Async I/O frees a worker while a socket
waits. It does not serialize access to shared state. Do not hold a monitor
across await. Use finally for release even on cancellation. A ValueTask can
complete synchronously in local mode. The benchmark uses Result only on this
known synchronous path. Production code awaits it.

**Why does a write return 409?** Both operators may have read revision seven.
They compete to insert eight. The primary key admits only one. A client should
read eight and reconcile intent before submitting nine. Rolling back creates a
new revision, which preserves monotonicity.

**Is a retry always safe?** The server may have committed work before a socket
closed. Even a PUT can have side effects and a streamed body cannot generally
be read twice. Gatekeeper is conservative. Demonstrate this with the Nginx
drop endpoint in smoke.py and explain why a partial response cannot be replaced.

**What does the benchmark prove?** Explain the workload, sample variation,
allocation counter and absence of network traffic. Avoid extrapolating the
results to HTTP throughput. Read performance.md before quoting figures.

## Hands-on extension

Implement a third balancing policy in a separate branch. Try power of two
choices. Sample two distinct eligible targets and select the less busy one.
Explain how skipping open circuits affects complexity. Test zero, one and many
eligible targets, ties and concurrent acquisition. Inject deterministic sampling
for tests. Compare selection cost and maximum active count with least-active
under uneven request durations. Save the exact commands, environment and raw
results. Describe which parts you personally implemented, tested or reviewed
and where you used AI assistance.
