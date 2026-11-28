using Microsoft.AspNetCore.Identity;

namespace MyLifeHub.Infrastructure.Persistence;

public sealed class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
}

/// <summary>
/// Modül 1 Site Stüdyosu verisinin kullanıcı bazlı (OwnerUserId) SQLite kalıcılık kaydı.
/// </summary>
public sealed class WebsiteStudioRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OwnerUserId { get; set; } = string.Empty;
    public string PublicSlug { get; set; } = string.Empty;
    public bool IsSitePublished { get; set; }
    public int? ActivePublishedVersionNumber { get; set; }
    public string StateJson { get; set; } = "{}";
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
