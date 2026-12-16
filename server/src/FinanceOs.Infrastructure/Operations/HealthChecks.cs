using FinanceOs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FinanceOs.Infrastructure.Operations;

/// <summary>Readiness: the database answers a real query, not just that the process is alive.</summary>
public sealed class DatabaseHealthCheck(FinanceDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(3));
            await db.Portfolios.AsNoTracking().Select(p => p.Id).FirstOrDefaultAsync(cts.Token);
            return HealthCheckResult.Healthy();
        }
#pragma warning disable CA1031 // a health check reports failure; it must not throw
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return HealthCheckResult.Unhealthy("Database query failed.", ex);
        }
    }
}

/// <summary>SQLite fails hard on a full disk; warn well before that happens.</summary>
public sealed class DiskSpaceHealthCheck(SqliteBackup backup) : IHealthCheck
{
    private const long DegradedBytes = 2L * 1024 * 1024 * 1024;
    private const long UnhealthyBytes = 256L * 1024 * 1024;

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(backup.Directory)) ?? AppContext.BaseDirectory;
        var free = new DriveInfo(Path.GetPathRoot(dir) ?? "/").AvailableFreeSpace;
        var data = new Dictionary<string, object> { ["freeMb"] = free / 1024 / 1024 };
        var result = free < UnhealthyBytes ? HealthCheckResult.Unhealthy("Disk almost full.", data: data)
            : free < DegradedBytes ? HealthCheckResult.Degraded("Disk space low.", data: data)
            : HealthCheckResult.Healthy(data: data);
        return Task.FromResult(result);
    }
}

/// <summary>Degraded (still serving) when no backup has been taken in the last two days.</summary>
public sealed class BackupHealthCheck(SqliteBackup backup, TimeProvider clock) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var last = backup.LastBackupAt();
        var data = new Dictionary<string, object> { ["lastBackup"] = last?.ToString("O") ?? "never" };
        var result = last is { } at && clock.GetUtcNow() - at < TimeSpan.FromHours(48)
            ? HealthCheckResult.Healthy(data: data)
            : HealthCheckResult.Degraded("No backup in the last 48 hours.", data: data);
        return Task.FromResult(result);
    }
}
