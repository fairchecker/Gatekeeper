using System.Text.Json;
using Npgsql;

namespace Gatekeeper;

public record Change(long Version, Rule[] Rules);

public sealed class Routes(string[] allowed, NpgsqlDataSource? db, ILogger<Routes> log) : BackgroundService
{
    private Snapshot current = new(0, [new("/api", allowed)], allowed);
    public Snapshot Current => Volatile.Read(ref current);

    public override async Task StartAsync(CancellationToken token)
    {
        if (db == null) return;
        await using var connection = await db.OpenConnectionAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await using var setup = new NpgsqlCommand("""
            SELECT pg_advisory_xact_lock(314159);
            CREATE TABLE IF NOT EXISTS route_history(
                version bigint PRIMARY KEY,
                rules jsonb NOT NULL,
                published_at timestamptz NOT NULL DEFAULT now()
            );
            """, connection, tx);
        await setup.ExecuteNonQueryAsync(token);
        await tx.CommitAsync(token);
        await Refresh(token);
        await base.StartAsync(token);
    }

    public async Task<IResult> Publish(Change change, CancellationToken token)
    {
        var before = Current;
        if (change.Version != before.Version) return Results.Conflict();
        Snapshot candidate;
        try { candidate = new Snapshot(before.Version + 1, change.Rules, allowed); }
        catch (ArgumentException e) { return Results.BadRequest(e.Message); }

        if (db != null)
        {
            await using var command = db.CreateCommand("""
                INSERT INTO route_history(version,rules) VALUES ($1,$2::jsonb)
                ON CONFLICT DO NOTHING
                """);
            command.Parameters.AddWithValue(candidate.Version);
            command.Parameters.AddWithValue(JsonSerializer.Serialize(change.Rules));
            try
            {
                if (await command.ExecuteNonQueryAsync(token) == 0) return Results.Conflict();
            }
            catch (NpgsqlException e)
            {
                log.LogError(e, "Routing write failed");
                return Results.StatusCode(503);
            }
        }
        var prior = Interlocked.CompareExchange(ref current, candidate, before);
        if (db == null && prior != before) return Results.Conflict();
        return Results.Ok(new { candidate.Version });
    }

    private async Task Refresh(CancellationToken token)
    {
        var before = Current;
        await using var command = db!.CreateCommand("""
            SELECT version, rules FROM route_history WHERE version > $1 ORDER BY version DESC LIMIT 1
            """);
        command.Parameters.AddWithValue(before.Version);
        await using var reader = await command.ExecuteReaderAsync(token);
        if (await reader.ReadAsync(token))
        {
            var next = new Snapshot(reader.GetInt64(0), JsonSerializer.Deserialize<Rule[]>(reader.GetString(1))!, allowed);
            Interlocked.CompareExchange(ref current, next, before);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await Refresh(stoppingToken); }
            catch (Exception e) when (e is NpgsqlException or ArgumentException or JsonException or TimeoutException)
            {
                log.LogError(e, "Keeping routing revision {Version}", Current.Version);
            }
        }
    }
}
