using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Calendar;
using MyLifeHub.Application.Modules.Finance;
using MyLifeHub.Application.Modules.Knowledge;
using MyLifeHub.Application.Modules.Social;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Infrastructure.AI;
using MyLifeHub.Infrastructure.Calendar;
using MyLifeHub.Infrastructure.Finance;
using MyLifeHub.Infrastructure.Knowledge;
using MyLifeHub.Infrastructure.Persistence;
using MyLifeHub.Infrastructure.Social;
using MyLifeHub.Infrastructure.Storage;
using MyLifeHub.Infrastructure.Website;

namespace MyLifeHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        string contentRootPath)
    {
        services.Configure<UserProfileOptions>(configuration.GetSection(UserProfileOptions.SectionName));
        services.Configure<GeminiOptions>(configuration.GetSection(GeminiOptions.SectionName));

        // EF Core + SQLite kalıcılık (NFR-BUT-01 / NFR-GUV-01)
        var dataDir = Path.Combine(contentRootPath, "App_Data");
        Directory.CreateDirectory(dataDir);
        var defaultDbPath = Path.Combine(dataDir, "mylifehub.db");
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? $"Data Source={defaultDbPath}";

        services.AddDbContext<MyLifeHubDbContext>(options => options.UseSqlite(connectionString));

        // ASP.NET Core Identity (NFR-GUV-01 / KT-06)
        services.AddIdentity<ApplicationUser, IdentityRole>(options =>
        {
            options.Password.RequireDigit = true;
            options.Password.RequiredLength = 6;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequireUppercase = false;
            options.User.RequireUniqueEmail = true;
        })
        .AddEntityFrameworkStores<MyLifeHubDbContext>()
        .AddDefaultTokenProviders();

        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/Account/Login";
            options.AccessDeniedPath = "/Account/Login";
            options.Cookie.HttpOnly = true;
            options.Cookie.Name = "MyLifeHub.Auth";
        });

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserService, HttpCurrentUserService>();
        services.AddSingleton<IAiPrivacyFilter, AiPrivacyFilter>();
        services.AddScoped<IFileStorageService, LocalFileStorageService>();

        // Modül 1: Site Stüdyosu servisleri
        services.AddSingleton<ICvParserService, CvParserService>();
        services.AddSingleton<IPublicCvGenerator, PublicCvDocxGenerator>();
        services.AddScoped<IWebsiteStudioService, EfWebsiteStudioService>();

        // Modül 2: Finans ve Üyelikler
        services.AddSingleton<IStatementParserService, StatementParserService>();
        services.AddScoped<IFinanceService, EfFinanceService>();

        // Modül 3 & 4: Aile/Sosyal ve Takvim
        services.AddScoped<ICalendarService, EfCalendarService>();
        services.AddScoped<ISocialService, EfSocialService>();

        // Modül 5: Kişisel Bilgi Merkezi & OCR
        services.AddScoped<IOcrService, LocalOcrService>();
        services.AddScoped<IKnowledgeService, EfKnowledgeService>();

        services.AddHttpClient<IAiAssistantService, GeminiAiService>(client =>
        {
            var timeoutSeconds = configuration.GetValue<int?>($"{GeminiOptions.SectionName}:TimeoutSeconds") ?? 30;
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        });

        return services;
    }
}
