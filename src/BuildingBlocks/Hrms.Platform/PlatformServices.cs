using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hrms.Platform;

public static class PlatformServices
{
    public const string MigrationsAssembly = "Hrms.Migrator";

    /// <summary>The caller must also register an ICurrentUser: it decides which customer's database is opened.</summary>
    public static IServiceCollection AddPlatform(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<Dictionary<string, TenantOptions>>(configuration.GetSection("Tenants"));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<TenantCatalog>();
        services.TryAddSingleton<IVirusScanner, ClamScanner>();
        services.AddSingleton(new SecretBox(configuration));
        services.AddHttpClient(Outside.Client, client => (client.Timeout, client.MaxResponseContentBufferSize) = (TimeSpan.FromSeconds(20), 1024 * 1024))
            .ConfigurePrimaryHttpMessageHandler(() => Outside.Handler(configuration.GetValue("Outside:AllowPrivate", false)));
        services.AddScoped<BusinessCalendar>();
        services.AddDbContext<HrmsDbContext>((provider, options) =>
        {
            var tenant = provider.GetRequiredService<TenantCatalog>()
                .Get(provider.GetRequiredService<ICurrentUser>().TenantId);
            options.UseSqlServer(tenant.ConnectionString, sql => sql.MigrationsAssembly(MigrationsAssembly));
        });
        return services;
    }
}
