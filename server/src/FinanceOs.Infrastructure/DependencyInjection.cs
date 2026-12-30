using FinanceOs.Application;
using FinanceOs.Application.Banking;
using FinanceOs.Application.Mail;
using FinanceOs.Application.Markets;
using FinanceOs.Application.Notices;
using FinanceOs.Infrastructure.ApiKeys;
using FinanceOs.Infrastructure.Identity;
using FinanceOs.Infrastructure.Mail;
using FinanceOs.Infrastructure.Markets;
using FinanceOs.Infrastructure.Operations;
using FinanceOs.Infrastructure.Persistence;
using FinanceOs.Infrastructure.Realtime;
using FinanceOs.Infrastructure.Statements;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FinanceOs.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connection = configuration.GetConnectionString("Finance")
            ?? throw new InvalidOperationException("Connection string 'Finance' is not configured.");

        services.AddDbContext<FinanceDbContext>(o => o.UseSqlite(connection));
        services.AddScoped<IPortfolioStore, PortfolioStore>();
        services.AddScoped<IBankingStore, BankingStore>();
        services.AddScoped<INoticeStore, NoticeStore>();
        services.AddSingleton<IStatementReader, PdfStatementReader>();
        services.AddSingleton<IStatementReader, CsvStatementReader>();
        services.AddScoped<ApiKeyService>();
        services.AddSingleton<SqliteBackup>();
        services.AddHostedService<BackupScheduler>();
        services.AddSingleton<ChangeHub>();

        // Market data: fixed public hosts only, small replies, short timeouts. One dead source never blocks another.
        services.AddHttpClient(MarketHttp.ClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(20);
            c.MaxResponseContentBufferSize = 4 * 1024 * 1024;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("FinanceOS/2.0");
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            MaxAutomaticRedirections = 3,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = TimeSpan.FromSeconds(10),
            ConnectCallback = PublicNetwork.ConnectAsync,
        });
        services.AddScoped<IMarketStore, MarketStore>();
        services.AddSingleton<IMarketSource, PublicMarketSource>();
        services.AddSingleton<INewsSource, RssNewsSource>();
        services.AddSingleton<MarketWorker>();
        services.AddSingleton<IMarketRefresher>(sp => sp.GetRequiredService<MarketWorker>());
        services.AddHostedService(sp => sp.GetRequiredService<MarketWorker>());

        // Bank email: Google's own hosts only, no redirects followed, replies capped a little above the largest statement.
        services.AddHttpClient(GmailMailbox.ClientName, c =>
        {
            c.Timeout = TimeSpan.FromSeconds(30);
            c.MaxResponseContentBufferSize = 20 * 1024 * 1024;
            c.DefaultRequestHeaders.UserAgent.ParseAdd("FinanceOS/2.0");
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
        {
            AutomaticDecompression = System.Net.DecompressionMethods.All,
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = TimeSpan.FromSeconds(10),
            ConnectCallback = PublicNetwork.ConnectAsync,
        });
        services.AddSingleton<ISecretBox, SecretBox>();
        services.AddSingleton<IMailbox, GmailMailbox>();
        services.AddSingleton<IBankMailReader, BankMailReader>();
        services.AddScoped<IMailStore, MailStore>();
        services.AddSingleton<MailWorker>();
        services.AddSingleton<IMailChecker>(sp => sp.GetRequiredService<MailWorker>());
        services.AddHostedService(sp => sp.GetRequiredService<MailWorker>());
        services.AddSingleton<IChangeNotifier>(sp => sp.GetRequiredService<ChangeHub>());

        // OWASP A07: Identity's PBKDF2 hashing + lockout; length-first passphrase policy (NIST SP 800-63B).
        services
            .AddIdentityCore<AppUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 12;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequiredUniqueChars = 4;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddSignInManager()
            .AddEntityFrameworkStores<FinanceDbContext>();

        return services;
    }
}
