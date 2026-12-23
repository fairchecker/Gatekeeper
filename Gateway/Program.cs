using StackExchange.Redis;
using Proxy = Gatekeeper.Proxy;
using Gatekeeper;
using Yarp.ReverseProxy.Forwarder;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders().AddJsonConsole();
var allowed = (builder.Configuration["Origins"] ?? "http://localhost:9000").Split(',');
await using var db = builder.Configuration["Database"] is string connection
    ? Npgsql.NpgsqlDataSource.Create(connection) : null;
builder.Services.AddSingleton(sp => new Routes(allowed, db, sp.GetRequiredService<ILogger<Routes>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Routes>());
builder.Services.AddHttpForwarder();
builder.Services.AddSingleton<Proxy>();
builder.Services.AddHostedService<Probes>();
var app = builder.Build();

var routes = app.Services.GetRequiredService<Routes>();
var metrics = new Telemetry();
app.Use(metrics.Measure);
var credentials = new Credentials(builder.Configuration);
using var redis = builder.Configuration["Redis"] is string address ? await Connect(address) : null;
var burst = builder.Configuration.GetValue("Burst", 100);
var rate = builder.Configuration.GetValue("Rate", 50);
if (rate is < 1 or > 100000 || burst is < 1 or > 100000) throw new ArgumentException("Invalid quota");
var quota = new Quota(redis, burst, (int)Math.Ceiling(1000000d / rate));

app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path;
    if (path == "/_live" && HttpMethods.IsGet(ctx.Request.Method)) { await next(); return; }
    bool admin = path.StartsWithSegments("/_admin");
    int status = credentials.Check(ctx.Request.Headers.Authorization.ToString(), admin);
    if (status != 200)
    {
        if (status == 401) ctx.Response.Headers.WWWAuthenticate = "Bearer";
        ctx.Response.StatusCode = status;
        return;
    }
    ctx.Request.Headers.Remove("Authorization");
    if (!admin)
    {
        try
        {
            long delay = await quota.Delay();
            if (delay > 0)
            {
                ctx.Response.Headers.RetryAfter = ((delay + 999999) / 1000000).ToString();
                ctx.Response.StatusCode = 429;
                return;
            }
        }
        catch (RedisException)
        {
            ctx.Response.StatusCode = 503;
            return;
        }
    }
    await next();
});

app.MapGet("/_admin/routes", () =>
{
    var snapshot = routes.Current;
    return new Change(snapshot.Version, snapshot.Pools.Select(p => p.Rule).ToArray());
});
app.MapPut("/_admin/routes", (Change change, CancellationToken token) => routes.Publish(change, token));
app.MapGet("/_admin/metrics", () => Results.Text(metrics.Export(), "text/plain; version=0.0.4"));
app.MapGet("/_live", () => Results.Ok());
app.Map("/{**path}", async (HttpContext ctx, Proxy proxy) =>
{
    if (ctx.Request.Path.StartsWithSegments("/_admin")) { ctx.Response.StatusCode = 404; return; }
    var pool = routes.Current.Match(ctx.Request.Path);
    if (pool is null) { ctx.Response.StatusCode = 404; return; }
    await proxy.Send(ctx, pool);
});
app.Run();

static Task<ConnectionMultiplexer> Connect(string address)
{
    var options = ConfigurationOptions.Parse(address);
    options.AbortOnConnectFail = false;
    options.AsyncTimeout = 1000;
    options.BacklogPolicy = BacklogPolicy.FailFast;
    return ConnectionMultiplexer.ConnectAsync(options);
}
