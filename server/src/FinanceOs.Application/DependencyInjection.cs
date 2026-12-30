using Microsoft.Extensions.DependencyInjection;

namespace FinanceOs.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<PortfolioService>();
        services.AddScoped<Banking.BankingService>();
        services.AddScoped<Banking.RepaymentService>();
        services.AddScoped<Notices.NoticeService>();
        services.AddSingleton<Markets.MarketBoard>();
        services.AddScoped<Markets.MarketService>();
        services.AddSingleton<Mail.MailSignIns>();
        services.AddScoped<Mail.MailSync>();
        services.AddScoped<Mail.MailService>();
        return services;
    }
}
