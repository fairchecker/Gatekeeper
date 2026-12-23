using Microsoft.AspNetCore.Http.Features;
using Yarp.ReverseProxy.Forwarder;

namespace Gatekeeper;

public sealed class Proxy(IHttpForwarder forwarder, ILogger<Proxy> log) : IDisposable
{
    private readonly HttpMessageInvoker client = new(new SocketsHttpHandler
    {
        UseCookies = false, UseProxy = false, AllowAutoRedirect = false,
        ConnectTimeout = TimeSpan.FromSeconds(2),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    });
    private static readonly ForwarderRequestConfig Options = new() { ActivityTimeout = TimeSpan.FromSeconds(30) };

    public async Task Send(HttpContext context, Pool pool)
    {
        var request = context.Request;
        var replayable = (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && context.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == false
            && !request.Headers.ContainsKey("Upgrade");
        foreach (var name in request.Headers.Keys.Where(k =>
            k.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
            k.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)).ToArray())
            request.Headers.Remove(name);

        Target? previous = null;
        while (true)
        {
            var target = pool.Acquire(previous);
            if (target is null)
            {
                context.Response.StatusCode = previous is null ? 503 : 502;
                return;
            }
            bool? success = null;
            try
            {
                var error = await forwarder.SendAsync(context, target.Origin, client, Options, HttpTransformer.Empty);
                if (context.RequestAborted.IsCancellationRequested) return;
                success = error == ForwarderError.None ? context.Response.StatusCode < 500 :
                    error is ForwarderError.Request or ForwarderError.RequestTimedOut ? false : null;
                if (success == false)
                    log.LogWarning("Origin {Origin} returned {Code}, forwarding result {Error}", target.Origin,
                        context.Response.StatusCode, error);
                if (!replayable || previous != null || error != ForwarderError.Request ||
                    context.Response.HasStarted) return;
                previous = target;
                context.Response.Clear();
            }
            finally { pool.Release(target, success); }
        }
    }

    public void Dispose() => client.Dispose();
}

public sealed class Probes(Routes routes) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        }) { Timeout = TimeSpan.FromSeconds(2) };
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var pools = routes.Current.Pools;
            await Task.WhenAll(pools.SelectMany(p => p.Targets).Select(t => t.Origin).Distinct().Select(async origin =>
            {
                bool healthy = false;
                try
                {
                    using var response = await client.GetAsync(origin + "/health", HttpCompletionOption.ResponseHeadersRead, stoppingToken);
                    healthy = response.IsSuccessStatusCode;
                }
                catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { }
                foreach (var pool in pools)
                    foreach (var target in pool.Targets.Where(t => t.Origin == origin))
                        pool.Probe(target, healthy);
            }));
        }
    }
}
