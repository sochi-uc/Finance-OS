using System.Collections.Concurrent;
using FinanceOs.Application;
using FinanceOs.Application.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FinanceOs.Infrastructure.Mail;

/// <summary>Looks for new bank emails every few minutes, and straight away when asked. One owner at a time, so one inbox can't crowd out the server.</summary>
internal sealed class MailWorker(
    IServiceScopeFactory scopes, IChangeNotifier notifier, IConfiguration config, TimeProvider clock, ILogger<MailWorker> log) : BackgroundService, IMailChecker
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ManualGap = TimeSpan.FromMinutes(1);

    private readonly bool _enabled = config.GetValue("Mail:Enabled", true);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly ConcurrentQueue<string> _asked = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastAsked = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, MailProgress> _running = new(StringComparer.Ordinal);

    public MailProgress? Progress(string ownerId) => _running.GetValueOrDefault(ownerId);

    public bool RequestCheck(string ownerId, bool always = false)
    {
        var now = clock.GetUtcNow();
        if (!always && _lastAsked.TryGetValue(ownerId, out var last) && now - last < ManualGap) return false;
        _lastAsked[ownerId] = now;
        if (!_asked.Contains(ownerId)) _asked.Enqueue(ownerId);
        if (!_enabled) return false; // nothing would ever clear the "checking" state
        _running.TryAdd(ownerId, new MailProgress(string.Empty, 0, 0)); // the screen shows "checking" from the first moment
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already awake.
        }

        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enabled) return;
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await RunAsync(await ConnectedAsync(stoppingToken), stoppingToken);
                var next = clock.GetUtcNow() + Every;
                while (clock.GetUtcNow() < next && !stoppingToken.IsCancellationRequested)
                {
                    if (!await _wake.WaitAsync(next - clock.GetUtcNow() is { Ticks: > 0 } left ? left : TimeSpan.Zero, stoppingToken)) break;
                    await RunAskedAsync(stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
    }

    internal async Task RunAskedAsync(CancellationToken ct)
    {
        var owners = new List<string>();
        while (_asked.TryDequeue(out var owner)) owners.Add(owner);
        await RunAsync(owners, ct);
    }

    private async Task<IReadOnlyList<string>> ConnectedAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IMailStore>().ConnectedOwnersAsync(ct);
    }

    internal async Task RunAsync(IReadOnlyList<string> owners, CancellationToken ct)
    {
        foreach (var owner in owners)
        {
            var asked = _running.ContainsKey(owner);
            _running[owner] = new MailProgress(string.Empty, 0, 0);
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<MailSync>().RunAsync(owner, p => _running[owner] = p, ct);
            }
#pragma warning disable CA1031 // one inbox's trouble must not stop the next check
            catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
            {
                log.LogError("Mail check failed: {Kind}", ex.GetType().Name); // the message could quote an email, so only the kind is logged
            }
            finally
            {
                _running.TryRemove(owner, out _);
            }

            if (asked) notifier.PublishBanking(owner);
        }
    }

    public override void Dispose()
    {
        _wake.Dispose();
        base.Dispose();
    }
}
