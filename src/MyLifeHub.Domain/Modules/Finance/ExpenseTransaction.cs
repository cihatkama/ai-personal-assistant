using MyLifeHub.Domain.Common;

namespace MyLifeHub.Domain.Modules.Finance;

/// <summary>
/// Modül 2 (Hafta 2): Harcama, iade ve tekrarlayan üyelik kayıtları.
/// </summary>
public class ExpenseTransaction : BaseEntity
{
    public DateOnly TransactionDate { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "TRY";
    public string Category { get; set; } = "Diğer";
    public bool IsRefund { get; set; }
    public string? SourceStatementHash { get; set; }
}
