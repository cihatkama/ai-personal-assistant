using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Infrastructure;
using MyLifeHub.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

var keysDirectory = new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys"));
keysDirectory.Create();
builder.Services.AddDataProtection().PersistKeysToFileSystem(keysDirectory);

builder.Services.AddControllersWithViews();
builder.Services.AddInfrastructure(builder.Configuration, builder.Environment.ContentRootPath);

// K5: Ziyaretçi AI uç noktası için IP bazlı hız sınırı (dakikada 5 istek)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("VisitorAiPolicy", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

var app = builder.Build();

// SQLite veritabanını oluştur (mevcut DB'de eksik tablo varsa güvenli şekilde tamamla) ve varsayılan kullanıcıyı seed et
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MyLifeHubDbContext>();
    await db.Database.EnsureCreatedAsync();

    // Eğer önceki sürümden kalan bir DB dosyası varsa yeni modül tablolarının oluşturulduğundan emin ol
    var conn = db.Database.GetDbConnection();
    await conn.OpenAsync();
    using (var checkCmd = conn.CreateCommand())
    {
        checkCmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ExpenseTransactions';";
        var count = Convert.ToInt32(await checkCmd.ExecuteScalarAsync());
        if (count == 0)
        {
            var script = db.Database.GenerateCreateScript();
            foreach (var stmt in script.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (stmt.StartsWith("CREATE TABLE ", StringComparison.OrdinalIgnoreCase))
                {
                    var safeStmt = stmt.Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase);
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = safeStmt;
                    await cmd.ExecuteNonQueryAsync();
                }
                else if (stmt.StartsWith("CREATE UNIQUE INDEX ", StringComparison.OrdinalIgnoreCase))
                {
                    var safeStmt = stmt.Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase);
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = safeStmt;
                    await cmd.ExecuteNonQueryAsync();
                }
                else if (stmt.StartsWith("CREATE INDEX ", StringComparison.OrdinalIgnoreCase))
                {
                    var safeStmt = stmt.Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ", StringComparison.OrdinalIgnoreCase);
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = safeStmt;
                    await cmd.ExecuteNonQueryAsync();
                }
            }
        }
    }

    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var profileOptions = scope.ServiceProvider.GetRequiredService<IOptions<UserProfileOptions>>().Value;

    const string defaultEmail = "cihat@mylifehub.local";
    if (await userManager.FindByEmailAsync(defaultEmail) is null)
    {
        var defaultUser = new ApplicationUser
        {
            UserName = defaultEmail,
            Email = defaultEmail,
            FullName = profileOptions.GetDisplayFullName(),
            EmailConfirmed = true
        };
        await userManager.CreateAsync(defaultUser, "MyLifeHub123!");
    }
}

// NFR-YER-01: Varsayılan Türkçe (tr-TR) tarih ve para biçimi
var turkishCulture = new CultureInfo("tr-TR");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(turkishCulture),
    SupportedCultures = [turkishCulture],
    SupportedUICultures = [turkishCulture]
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

public partial class Program { }
