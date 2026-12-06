using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Infrastructure.Data;
using PMS.Infrastructure.Services.Llm;

namespace PMS.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(connectionString, b => b
                .MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName)
                .MigrationsHistoryTable("__EFMigrationsHistory", PMS.Domain.Constants.AppConstants.PmsSchema)));

        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<ApplicationDbContext>());
        services.AddScoped<ITokenService, PMS.Infrastructure.Services.TokenService>();
        services.AddSingleton<IPasswordHasher, PMS.Infrastructure.Services.PasswordHasher>();
        services.AddSingleton<IBlobStorageService, PMS.Infrastructure.Services.BlobStorageService>();
        services.AddSingleton<ICredentialProtector, PMS.Infrastructure.Services.AesGcmCredentialProtector>();
        services.AddSingleton<ILlmClock, SystemLlmClock>();
        services.AddSingleton<ILlmRetryDelay, LlmRetryDelay>();
        services.AddSingleton<LlmCircuitBreaker>();

        var assistant = configuration.GetSection(AssistantOptions.SectionName).Get<AssistantOptions>()
            ?? new AssistantOptions();
        if (assistant.UseFakeLlm)
        {
            services.AddSingleton<ILlmClient, LocalFakeLlmClient>();
        }
        else
        {
            services.AddHttpClient<ILlmClient, NvidiaLlmClient>((sp, client) =>
                {
                    var nvidia = sp.GetRequiredService<IOptions<AssistantOptions>>().Value.Nvidia;
                    if (Uri.TryCreate(nvidia.BaseUrl, UriKind.Absolute, out var baseUri))
                    {
                        var text = baseUri.ToString().EndsWith('/') ? baseUri.ToString() : baseUri + "/";
                        client.BaseAddress = new Uri(text);
                    }

                    var seconds = nvidia.TimeoutSeconds > 0
                        ? nvidia.TimeoutSeconds
                        : AppConstants.AssistantLlmTimeoutSeconds;
                    client.Timeout = TimeSpan.FromSeconds(seconds);
                })
                .RemoveAllLoggers();
        }

        return services;
    }
}
