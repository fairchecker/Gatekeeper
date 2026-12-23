# Gatekeeper

[![CI](https://github.com/fairchecker/Gatekeeper/actions/workflows/ci.yml/badge.svg)](https://github.com/fairchecker/Gatekeeper/actions/workflows/ci.yml)

A .NET 10 HTTP gateway for exploring how two replicas coordinate traffic,
recover from upstream failures and apply live configuration changes.

Gatekeeper owns routing, scheduling, circuit state, admission and configuration.
YARP's low-level forwarder handles HTTP streaming and protocol headers.
The demo runs two gateways, two Nginx origins, Redis and PostgreSQL.

## Run the demo

Use Docker Compose v2 from the repository root. Build the shared image once.

```sh
docker compose build edge
docker compose up -d
curl -i http://localhost:18080/_live
curl -H 'Authorization: Bearer demo-client-key-12345' 'http://localhost:18080/api/items?q=1'
curl -H 'Authorization: Bearer demo-client-key-12345' 'http://localhost:18080/api/items?q=1'
```

Expect alternating blue and green responses after startup. Stop one server with
`docker compose stop blue`. After a probe cycle, requests go to green.
Run `docker compose start blue` to restore it. Both gateways bind only to
loopback on ports 18080 and 18081. The published demo keys and HTTP transport
are suitable only for local use.

## Change routing without restarting

```sh
admin='Authorization: Bearer demo-operator-key-12345'
curl -H "$admin" http://localhost:18080/_admin/routes
curl -i -X PUT -H "$admin" -H 'Content-Type: application/json' \
  -d '{"version":0,"rules":[{"prefix":"/api","origins":["http://blue","http://green"],"policy":"least-active"}]}' \
  http://localhost:18080/_admin/routes
sleep 3
curl -H "$admin" http://localhost:18081/_admin/routes
curl -H "$admin" http://localhost:18080/_admin/metrics
```

PUT replaces the full ruleset. Use the version from GET. A fresh database starts
at zero. A stale version returns 409. Read the latest rules and reconcile changes
before retrying. Invalid rules return 400. PostgreSQL keeps all committed revisions.
To roll back, submit a previous ruleset against the current version.

| Request | Credential | Behavior |
|---|---|---|
| GET /_live | none | Process liveness only |
| GET, PUT /_admin/routes | operator | Read or replace routes |
| GET /_admin/metrics | operator | Prometheus text counters per process |
| Any matching data path | client | Preserve path and query, strip gateway credentials |

Missing or invalid credentials return 401. Wrong roles return 403.
Unmatched client paths return 404. Quota denial returns 429 with Retry-After.
Unavailable quota storage or an empty healthy pool returns 503.

## Configuration

For standalone development set environment variables and run
`dotnet run --project Gateway --urls http://localhost:18080` with the .NET 10 SDK.

| Setting | Meaning |
|---|---|
| ClientKey, AdminKey | Required, distinct bearer secrets of at least 16 characters. Generate random values. Compose reads CLIENT_KEY and ADMIN_KEY. |
| Origins | Comma-separated canonical HTTP(S) authorities without trailing slashes. Default http://localhost:9000. Each must serve GET /health. |
| Rate, Burst | Permits per second and maximum stored permits. Defaults 50 and 100. Compose reads RATE and BURST. |
| Redis | Optional StackExchange.Redis endpoint. Omit for a process-local quota. Use a dedicated database per deployment. |
| Database | Optional Npgsql connection string. Omit for in-memory revisions lost on restart. |

Provide identical settings to both replicas. The built-in route covers /api.
Compose stores history in a named volume. `docker compose down` preserves it.

## Verification

```sh
dotnet test -c Release
dotnet run -c Release --project Bench
```

For the destructive **demo-only** integration suite use a fresh Compose project
on free ports. This publishes a route revision and stops demo dependencies.
Run from a POSIX shell with Python 3 and Docker Compose.

```sh
docker compose down
export COMPOSE_PROJECT_NAME=gktest RATE=1 BURST=8
docker compose build edge
docker compose up -d
python3 smoke.py
docker compose down -v
```

[Architecture and limits](docs/architecture.md) · [Local measurements](docs/performance.md) · [Interview guide](docs/interview.md)
