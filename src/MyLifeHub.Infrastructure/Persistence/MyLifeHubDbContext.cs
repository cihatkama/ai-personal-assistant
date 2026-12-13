using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MyLifeHub.Domain.Modules.Calendar;
using MyLifeHub.Domain.Modules.Finance;
using MyLifeHub.Domain.Modules.Knowledge;
using MyLifeHub.Domain.Modules.Social;

namespace MyLifeHub.Infrastructure.Persistence;

public sealed class MyLifeHubDbContext : IdentityDbContext<ApplicationUser>
{
    public MyLifeHubDbContext(DbContextOptions<MyLifeHubDbContext> options)
        : base(options)
    {
    }

    // Modül 1
    public DbSet<WebsiteStudioRecord> WebsiteStudios => Set<WebsiteStudioRecord>();

    // Modül 2
    public DbSet<ExpenseTransaction> ExpenseTransactions => Set<ExpenseTransaction>();
    public DbSet<SubscriptionRecord> Subscriptions => Set<SubscriptionRecord>();
    public DbSet<CategoryBudget> CategoryBudgets => Set<CategoryBudget>();
    public DbSet<StatementImportRecord> StatementImports => Set<StatementImportRecord>();

    // Modül 3
    public DbSet<ContactPerson> ContactPersons => Set<ContactPerson>();
    public DbSet<ImportantDateRecord> ImportantDates => Set<ImportantDateRecord>();
    public DbSet<MeetingNoteRecord> MeetingNotes => Set<MeetingNoteRecord>();

    // Modül 4
    public DbSet<CalendarEvent> CalendarEvents => Set<CalendarEvent>();

    // Modül 5
    public DbSet<ArchiveItem> ArchiveItems => Set<ArchiveItem>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        // SQLite'ta DateTimeOffset karşılaştırma (<, >) ve sıralama (ORDER BY) desteği için binary long dönüştürücü
        configurationBuilder.Properties<DateTimeOffset>()
            .HaveConversion<DateTimeOffsetToBinaryConverter>();
        configurationBuilder.Properties<DateTimeOffset?>()
            .HaveConversion<DateTimeOffsetToBinaryConverter>();
    }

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

        builder.Entity<ExpenseTransaction>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.AccountName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(300).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.IsDeleted, x.TransactionDate });
        });

        builder.Entity<SubscriptionRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(160).IsRequired();
            entity.Property(x => x.ProviderKey).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.IsDeleted });
        });

        builder.Entity<CategoryBudget>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Category).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Currency).HasMaxLength(10).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.Category, x.Currency }).IsUnique();
        });

        builder.Entity<StatementImportRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.AccountName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.FileHash).HasMaxLength(128).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.AccountName, x.FileHash });
        });

        builder.Entity<ContactPerson>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.FullName).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Relationship).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.IsDeleted, x.IsArchived });
        });

        builder.Entity<ImportantDateRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.IsDeleted, x.ContactPersonId });
        });

        builder.Entity<MeetingNoteRecord>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.IsDeleted, x.ContactPersonId });
        });

        builder.Entity<CalendarEvent>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(240).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.IsDeleted, x.StartAt });
            entity.HasIndex(x => new { x.OwnerUserId, x.ExternalSourceName, x.ExternalEventId });
        });

        builder.Entity<ArchiveItem>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.OwnerUserId).HasMaxLength(128).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(240).IsRequired();
            entity.Property(x => x.CollectionName).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => new { x.OwnerUserId, x.IsDeleted, x.ItemType });
        });
    }
}
