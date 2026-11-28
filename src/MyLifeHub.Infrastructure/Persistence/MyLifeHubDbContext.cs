using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MyLifeHub.Infrastructure.Persistence;

public sealed class MyLifeHubDbContext : IdentityDbContext<ApplicationUser>
{
    public MyLifeHubDbContext(DbContextOptions<MyLifeHubDbContext> options)
        : base(options)
    {
    }

    public DbSet<WebsiteStudioRecord> WebsiteStudios => Set<WebsiteStudioRecord>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<WebsiteStudioRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.PublicSlug).HasMaxLength(128).IsRequired();
            entity.Property(x => x.StateJson).IsRequired();

            entity.HasIndex(x => x.OwnerUserId).IsUnique();
            entity.HasIndex(x => x.PublicSlug);
        });
    }
}
