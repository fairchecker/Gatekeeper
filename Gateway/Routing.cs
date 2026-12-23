namespace Gatekeeper;

public record Rule(string Prefix, string[] Origins, string Policy = "round-robin");

public sealed class Snapshot
{
    public long Version { get; }
    public Pool[] Pools { get; }

    public Snapshot(long version, Rule[] rules, string[] allowed)
    {
        Version = version;
        if (rules is not { Length: >= 1 and <= 64 }) throw new ArgumentException("Invalid route count");
        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rules)
        {
            if (r?.Prefix is not { Length: >= 1 and <= 128 } p || !p.StartsWith('/') ||
                p.Length > 1 && p[1..].Split('/').Any(s => s.Length == 0 ||
                    s.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')) ||
                !prefixes.Add(p) || r.Policy is not ("round-robin" or "least-active") ||
                r.Origins is not { Length: >= 1 and <= 16 } origins ||
                origins.Distinct().Count() != origins.Length ||
                origins.Any(o => !allowed.Contains(o) || !Uri.TryCreate(o, UriKind.Absolute, out var u)
                    || u.Scheme is not ("http" or "https") || u.GetLeftPart(UriPartial.Authority) != o || u.UserInfo != ""))
                throw new ArgumentException("Invalid rule or disallowed origin");
        }
        Pools = rules.OrderByDescending(r => r.Prefix.Length).Select(r => new Pool(r)).ToArray();
    }

    public Pool? Match(PathString path) => Pools.FirstOrDefault(p =>
        p.Rule.Prefix == "/" || path.StartsWithSegments(p.Rule.Prefix));
}

public sealed class Target(string origin)
{
    public string Origin { get; } = origin;
    public int Active { get; internal set; }
    public int Failures { get; internal set; }
    public bool Open => Failures >= 3;
}

public sealed class Pool(Rule rule)
{
    private readonly Lock gate = new();
    private int cursor;
    public Rule Rule { get; } = rule;
    public Target[] Targets { get; } = rule.Origins.Select(o => new Target(o)).ToArray();

    // Selection and reservation form one operation. No network I/O under this lock.
    public Target? Acquire(Target? exclude = null)
    {
        lock (gate)
        {
            int best = -1;
            for (int i = 0; i < Targets.Length; i++)
            {
                int j = (cursor + i) % Targets.Length;
                var t = Targets[j];
                if (t == exclude || t.Open) continue;
                if (best < 0 || t.Active < Targets[best].Active) best = j;
                if (Rule.Policy == "round-robin") break;
            }
            if (best < 0) return null;
            cursor = (best + 1) % Targets.Length;
            Targets[best].Active++;
            return Targets[best];
        }
    }

    public void Release(Target target, bool? success)
    {
        lock (gate)
        {
            target.Active--;
            if (!target.Open && success.HasValue)
                target.Failures = success.Value ? 0 : target.Failures + 1;
        }
    }

    public void Probe(Target target, bool healthy)
    {
        lock (gate)
        {
            if (!healthy) target.Failures = 3;
            else if (target.Open) target.Failures = 0;
        }
    }
}
