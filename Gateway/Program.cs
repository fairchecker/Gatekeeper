using StackExchange.Redis;
using Proxy = Gatekeeper.Proxy;
using Gatekeeper;
using Yarp.ReverseProxy.Forwarder;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders().AddJsonConsole();
var allowed = (builder.Configuration["Origins"] ?? "http://localhost:9000").Split(',');
var routes = new Routes(allowed);
builder.Services.AddSingleton(routes);
builder.Services.AddHttpForwarder();
builder.Services.AddSingleton<Proxy>();
builder.Services.AddHostedService<Probes>();
var app = builder.Build();

var credentials = new Credentials(builder.Configuration);
using var redis = builder.Configuration["Redis"] is string address
    ? await ConnectionMultiplexer.ConnectAsync(address + ",abortConnect=false,asyncTimeout=1000") : null;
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

app.MapGet("/_live", () => Results.Ok());
app.Map("/{**path}", async (HttpContext ctx, Proxy proxy) =>
{
    if (ctx.Request.Path.StartsWithSegments("/_admin")) { ctx.Response.StatusCode = 404; return; }
    var pool = routes.Current.Match(ctx.Request.Path);
    if (pool is null) { ctx.Response.StatusCode = 404; return; }
    await proxy.Send(ctx, pool);
});
app.Run();

public sealed class Routes(string[] allowed)
{
    public volatile Snapshot Current = new(0, [new("/api", allowed)], allowed);
}
