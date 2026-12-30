using System.Collections.Concurrent;
using System.Diagnostics;
using Hrms.Platform;

namespace Hrms.WebApi;

/// <summary>Set while work runs for a customer without anybody having clicked.</summary>
public sealed class BackgroundCaller
{
    public string? TenantId { get; set; }
}

/// <summary>How one piece of due work went the last time, since the program started.</summary>
public sealed record WorkState(DateTimeOffset LastAt, DateTimeOffset? LastGoodAt, long Milliseconds, string? Problem);

/// <summary>Runs every module's due work for every customer. One failure never stops the others.</summary>
public sealed class BackgroundRunner(IServiceScopeFactory scopes, TenantCatalog tenants, IConfiguration configuration, ILogger<BackgroundRunner> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<(string Tenant, string Work), WorkState> _states = new();

    public IEnumerable<(string Work, WorkState State)> StatesOf(string tenant) => _states.Where(s => s.Key.Tenant == tenant).Select(s => (s.Key.Work, s.Value));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // 0 switches it off, for a second server or for tests.
        if (configuration.GetValue("Background:Minutes", 10) is not (> 0 and var minutes))
            return;
        // Beside each other, so that an email does not wait for a long payroll check.
        await Task.WhenAll(Every(TimeSpan.FromMinutes(minutes), RunSlowAsync), Every(TimeSpan.FromSeconds(30), RunPromptAsync));

        async Task Every(TimeSpan pause, Func<CancellationToken, Task> run)
        {
            using var timer = new PeriodicTimer(pause);
            do
                await run(stoppingToken);
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        await RunSlowAsync(ct);
        await RunPromptAsync(ct);
    }

    private Task RunSlowAsync(CancellationToken ct) => RunAsync<IBackgroundWork>((work, token) => work.RunAsync(token), ct);
    private Task RunPromptAsync(CancellationToken ct) => RunAsync<IPromptWork>((work, token) => work.RunAsync(token), ct);

    private async Task RunAsync<T>(Func<T, CancellationToken, Task> run, CancellationToken ct) where T : class
    {
        foreach (var tenant in tenants.All.Keys)
        {
            int count;
            using (var scope = Scope(tenant))
                count = scope.ServiceProvider.GetServices<T>().Count();
            for (var i = 0; i < count; i++)
            {
                // A scope of its own, so that what one left half done cannot be saved by the next.
                await using var scope = Scope(tenant);
                var work = scope.ServiceProvider.GetServices<T>().ElementAt(i);
                var (name, watch) = (work.GetType().Name, Stopwatch.StartNew());
                try
                {
                    await run(work, ct);
                    _states[(tenant, name)] = new(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, watch.ElapsedMilliseconds, null);
                }
                catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    logger.LogError(e, "Due work {Work} failed for customer {Tenant}. It runs again later.", name, tenant);
                    // Only the kind of the error: its text may hold data of a person.
                    _states[(tenant, name)] = new(DateTimeOffset.UtcNow, _states.GetValueOrDefault((tenant, name))?.LastGoodAt, watch.ElapsedMilliseconds, e.GetType().Name);
                }
            }
        }
    }

    private AsyncServiceScope Scope(string tenant)
    {
        var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<BackgroundCaller>().TenantId = tenant;
        return scope;
    }
}
