using MyLifeHub.Domain.Common;

namespace MyLifeHub.Domain.Modules.Finance;

/// <summary>
/// Modül 2 (Hafta 2): Harcama, iade ve tekrarlayan üyelik kayıtları (FR-FIN-01..08).
/// </summary>
public class ExpenseTransaction : BaseEntity
{
    public string AccountName { get; set; } = "Varsayılan Hesap";
    public DateOnly TransactionDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "TRY";
    public string Category { get; set; } = "Diğer";
    public bool IsRefund { get; set; }
    public string? SourceStatementHash { get; set; }
    public string? RowFingerprint { get; set; }
}

public enum SubscriptionStatus
{
    Active = 1,
    Paused = 2,
    Cancelled = 3
}

/// <summary>
/// FR-FIN-05 / FR-FIN-06: Kullanıcı tarafından yönetilen ve ekstrelerden tespit edilen üyelikler.
/// </summary>
public class SubscriptionRecord : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string ProviderKey { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "TRY";
    public DateOnly NextRenewalDate { get; set; }
    public int ReminderDaysBefore { get; set; } = 3;
    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Active;
    public bool HasAnomaly { get; set; }
    public string? AnomalyNote { get; set; }
}

/// <summary>
/// FR-FIN-07: Kategori bazlı aylık bütçe sınırı.
/// </summary>
public class CategoryBudget : BaseEntity
{
    public string Category { get; set; } = string.Empty;
    public decimal MonthlyLimit { get; set; }
    public string Currency { get; set; } = "TRY";
}

/// <summary>
/// FR-FIN-02: Mükerrer ekstre aktarımını engelleyen içe aktarma geçmişi.
/// </summary>
public class StatementImportRecord : BaseEntity
{
    public string AccountName { get; set; } = "Varsayılan Hesap";
    public string FileName { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;
    public int ImportedRowCount { get; set; }
    public DateTimeOffset ImportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
