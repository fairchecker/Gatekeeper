# Architecture

```mermaid
flowchart LR
  C[Client] --> A[Edge A]
  C --> B[Edge B]
  O[Operator] -->|GET or PUT| A
  A & B -->|GCRA script| R[(Redis)]
  A & B -->|publish and poll| P[(PostgreSQL)]
  A & B -->|stream and probe| X[Blue]
  A & B -->|stream and probe| Y[Green]
```

## Request path

ASP.NET Core middleware separates a single client credential from an operator
credential. Comparisons use fixed-size digests and FixedTimeEquals. Client
calls pay one permit before route lookup, including misses. Internal retries cost
no extra permits. The forwarder strips Authorization and untrusted forwarding
headers. Cookies supplied by clients still reach the upstream. The shared
SocketsHttpHandler disables its own cookie jar, proxy discovery and redirects.

Rules are sorted on publication. The first case-insensitive segment match wins.
A scan bounds work to 64 rules and avoids a more complex trie. Each pool has
up to 16 destinations. Round robin advances past the last reservation.
Least-active scans from the same rotating cursor to break ties fairly.
A short per-pool lock covers selection and reservation together. A finally block
releases the reservation after streaming. No lock spans an await.

## Failure semantics

Three consecutive measured failures (5xx or selected transport errors) open
a destination circuit. A failed health probe also opens it immediately.
Every five seconds a worker probes each distinct origin with a two-second
timeout. A successful probe restores traffic. This uses a dedicated recovery
probe instead of sending a real client request through a half-open circuit.
A shallow health endpoint can restore a broken application too soon.

Only a bodyless GET or HEAD without an Upgrade header can try one different
origin after a request transport failure before response headers start.
Timeouts and application 5xx responses are never replayed. Connect timeout is
two seconds and activity timeout is 30 seconds. A continuously progressing stream
can last longer. Circuit and active counters are local to each pool and reset
when a new revision is installed.

## Admission

Let I = ceil(1,000,000 / rate) microseconds and B = burst.
For time t and virtual finish time T, compute F = max(T,t) + I.
Accept if F ≤ t + B × I and store F. Otherwise return F − t − B × I
without changing T. Idle time replenishes capacity up to B. Rounding can
make the effective rate slightly lower than configured.

Local mode uses monotonic elapsed time and a lock. Distributed mode performs
the entire transition in one Redis Lua script. Redis TIME supplies a shared
wall clock. Expiry covers the time to refill an empty bucket. Clock jumps,
eviction or failover can disturb quotas. Redis errors fail closed. A timeout
can consume a permit even when the client sees an error.

## Publication

```mermaid
sequenceDiagram
  participant A as Edge A
  participant DB as route_history
  participant B as Edge B
  A->>DB: INSERT version N+1
  DB-->>A: committed
  B->>DB: INSERT version N+1
  DB-->>B: conflict
  B->>DB: poll latest version
  DB-->>B: N+1 and rules
  B->>B: validate and swap
```

An advisory transaction lock serializes startup DDL. Revision zero comes from
deployment settings. The unique version key arbitrates simultaneous writers
assuming append-only history. A compare-and-swap protects the local reference
against a racing refresh. Readers retain their selected pool. A polling replica
can lag by two seconds plus query time, or longer during outages. Existing nodes
keep serving the last valid snapshot. A cold start requires configured storage.
A lost response after commit requires a fresh GET to establish the outcome.

## Deployment boundary

This is a portfolio service for trusted origins. Use TLS termination, strong
secret management and network isolation before exposing it. The operator API
shares the listener. There is no identity provider, per-user quota, request
signing, durable audit identity or Redis high availability. Configure egress
restrictions independently of the origin allowlist. Admins can direct any
matched path to an allowed origin. Protect backend resources at the service.
Counters include administrative calls and are sampled independently.
Production deployment should move schema creation into migrations, enforce
history retention, and add per-origin latency histograms and traces.
