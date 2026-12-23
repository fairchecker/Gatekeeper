# Gatekeeper

A programmable edge for small HTTP services, built on ASP.NET Core 10.

## Delivery plan

1. Route by longest segment prefix. Exercise competing scheduling policies under contention.
2. Bound failure amplification with passive circuit breakers, active probes and safe replay.
3. Authenticate clients and operators. Enforce process-local and shared quotas.
4. Publish validated routing revisions through PostgreSQL and expose operational telemetry.
5. Exercise real upstream failures in Compose and compare admission costs against ASP.NET Core.
