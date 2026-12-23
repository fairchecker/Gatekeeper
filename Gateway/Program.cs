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

app.MapGet("/_live", () => Results.Ok());
app.Map("/{**path}", async (HttpContext ctx, Proxy proxy) =>
{
    var pool = routes.Current.Match(ctx.Request.Path);
    if (pool is null) { ctx.Response.StatusCode = 404; return; }
    await proxy.Send(ctx, pool);
});
app.Run();

public sealed class Routes(string[] allowed)
{
    public volatile Snapshot Current = new(0, [new("/api", allowed)], allowed);
}
