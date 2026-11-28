using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Infrastructure.AI;
using MyLifeHub.Infrastructure.Storage;
using MyLifeHub.Infrastructure.Website;

namespace MyLifeHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<UserProfileOptions>(configuration.GetSection(UserProfileOptions.SectionName));
        services.Configure<GeminiOptions>(configuration.GetSection(GeminiOptions.SectionName));
        services.AddSingleton<IAiPrivacyFilter, AiPrivacyFilter>();
        services.AddScoped<IFileStorageService, LocalFileStorageService>();

        // Modül 1: Site Stüdyosu servisleri
        services.AddSingleton<ICvParserService, CvParserService>();
        services.AddSingleton<IPublicCvGenerator, PublicCvDocxGenerator>();
        services.AddScoped<IWebsiteStudioService, JsonWebsiteStudioService>();

        services.AddHttpClient<IAiAssistantService, GeminiAiService>(client =>
        {
            var timeoutSeconds = configuration.GetValue<int?>($"{GeminiOptions.SectionName}:TimeoutSeconds") ?? 45;
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        });

        return services;
    }
}
