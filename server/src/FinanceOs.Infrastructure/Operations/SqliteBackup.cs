using System.Globalization;
using FinanceOs.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FinanceOs.Infrastructure.Operations;

/// <summary>
/// Consistent online backups of the SQLite database with <c>VACUUM INTO</c> (safe while the app is writing),
/// each one integrity-checked, keeping the newest N (steady state: backups never fill the disk).
/// Backups land in App_Data/backups, inside the volume that must itself be copied off the server.
/// </summary>
public sealed class SqliteBackup(IServiceScopeFactory scopes, IConfiguration config, TimeProvider clock, ILogger<SqliteBackup> log)
{
    public int Keep => Math.Clamp(config.GetValue("Backup:Keep", 14), 1, 365);

    public string Directory => config.GetValue<string>("Backup:Directory") is { Length: > 0 } d
        ? d
        : Path.Combine(DataDirectory(), "backups");

    /// <summary>The folder holding the database file, from the connection string.</summary>
    private string DataDirectory()
    {
        var source = new SqliteConnectionStringBuilder(config.GetConnectionString("Finance") ?? string.Empty).DataSource;
        return string.IsNullOrEmpty(source) ? AppContext.BaseDirectory : Path.GetDirectoryName(Path.GetFullPath(source)) ?? AppContext.BaseDirectory;
    }

    public async Task<string?> RunAsync(string reason, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var source = new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
        if (string.IsNullOrEmpty(source) || source == ":memory:" || !File.Exists(source)) return null;

        System.IO.Directory.CreateDirectory(Directory);
        var stamp = clock.GetUtcNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var target = Path.Combine(Directory, $"finance-{stamp}-{reason}.db");
        var quoted = target.Replace("'", "''", StringComparison.Ordinal);

#pragma warning disable EF1002 // the path is generated here, never user input; VACUUM INTO cannot take a parameter
        await db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{quoted}'", ct);
#pragma warning restore EF1002

        await using (var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = target, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
        {
            await check.OpenAsync(ct);
            await using var cmd = check.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check;";
            var result = (string?)await cmd.ExecuteScalarAsync(ct);
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(target);
                throw new InvalidOperationException($"Backup failed its integrity check: {result}");
            }
        }

        Prune();
        log.LogInformation("Backup written ({Reason}): {File}", reason, Path.GetFileName(target));
        return target;
    }

    public DateTimeOffset? LastBackupAt()
    {
        if (!System.IO.Directory.Exists(Directory)) return null;
        var newest = new DirectoryInfo(Directory).GetFiles("finance-*.db").MaxBy(f => f.LastWriteTimeUtc);
        return newest is null ? null : new DateTimeOffset(newest.LastWriteTimeUtc, TimeSpan.Zero);
    }

    private void Prune()
    {
        var files = new DirectoryInfo(Directory).GetFiles("finance-*.db").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        foreach (var old in files.Skip(Keep)) old.Delete();
    }
}

/// <summary>Takes a backup shortly after start-up when the last one is over a day old, then every 24 hours.</summary>
public sealed class BackupScheduler(SqliteBackup backup, IConfiguration config, TimeProvider clock, ILogger<BackupScheduler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Backup:Enabled", true)) return;
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), clock, stoppingToken);
            while (!stoppingToken.IsCancellationRequested)
            {
                var last = backup.LastBackupAt();
                if (last is null || clock.GetUtcNow() - last > TimeSpan.FromHours(23))
                {
                    try
                    {
                        await backup.RunAsync("daily", stoppingToken);
                    }
#pragma warning disable CA1031 // a failed backup must be logged and retried, never crash the app
                    catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
                    {
                        log.LogError(ex, "Scheduled backup failed; retrying in an hour");
                        await Task.Delay(TimeSpan.FromHours(1), clock, stoppingToken);
                        continue;
                    }
                }

                await Task.Delay(TimeSpan.FromHours(1), clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // shutting down
        }
    }
}
