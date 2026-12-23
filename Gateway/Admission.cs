using System.Security.Cryptography;
using System.Text;
using StackExchange.Redis;

namespace Gatekeeper;

public sealed class Credentials
{
    private readonly byte[] client;
    private readonly byte[] admin;

    public Credentials(IConfiguration config)
    {
        var a = config["ClientKey"];
        var b = config["AdminKey"];
        if (a is not { Length: >= 16 } || b is not { Length: >= 16 } || a == b)
            throw new InvalidOperationException("Configure distinct ClientKey and AdminKey (16+ characters)");
        client = Hash(a);
        admin = Hash(b);
    }

    private static byte[] Hash(string value) => SHA256.HashData(Encoding.UTF8.GetBytes(value));

    public int Check(string header, bool management)
    {
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return 401;
        var hash = Hash(header[7..]);
        bool isClient = CryptographicOperations.FixedTimeEquals(client, hash);
        bool isAdmin = CryptographicOperations.FixedTimeEquals(admin, hash);
        if (!isClient && !isAdmin) return 401;
        return isAdmin == management ? 200 : 403;
    }
}

// GCRA represents consumed capacity as a single virtual timestamp in microseconds.
public sealed class Schedule(int burst, int intervalUs)
{
    private readonly Lock gate = new();
    private long next;

    public long Delay(long now)
    {
        lock (gate)
        {
            long candidate = Math.Max(next, now) + intervalUs;
            long delay = candidate - now - (long)burst * intervalUs;
            if (delay > 0) return delay;
            next = candidate;
            return 0;
        }
    }
}

public sealed class Quota(IConnectionMultiplexer? redis, int burst, int intervalUs)
{
    private readonly Schedule local = new(burst, intervalUs);
    private readonly long start = TimeProvider.System.GetTimestamp();
    private const string Script = """
        local time = redis.call('TIME')
        local now = time[1]*1000000 + time[2]
        local interval = tonumber(ARGV[1])
        local window = interval * tonumber(ARGV[2])
        local candidate = math.max(now, tonumber(redis.call('GET', KEYS[1]) or '0')) + interval
        local delay = candidate - now - window
        if delay > 0 then return delay end
        redis.call('SET', KEYS[1], string.format('%.0f',candidate),'PX', math.ceil(window/1000)+1)
        return 0
        """;

    public async ValueTask<long> Delay()
    {
        if (redis == null) return local.Delay(TimeProvider.System.GetElapsedTime(start).Ticks / 10);
        return (long)await redis.GetDatabase().ScriptEvaluateAsync(Script, ["gatekeeper:v1:client"], [intervalUs, burst]);
    }
}
