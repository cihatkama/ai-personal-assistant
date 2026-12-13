using MyLifeHub.Domain.Modules.Finance;

namespace MyLifeHub.Application.Modules.Finance;

public sealed record ParsedStatementRowDto(
    int RowNumber,
    DateOnly TransactionDate,
    string Description,
    decimal Amount,
    string Currency,
    string SuggestedCategory,
    bool IsRefund,
    string RowFingerprint);

public sealed record InvalidStatementRowDto(
    int RowNumber,
    string RawContent,
    string ErrorReason);

public sealed record StatementPreviewResult(
    bool IsSuccess,
    string FileName,
    string AccountName,
    string FileHash,
    bool IsDuplicateFileForAccount,
    List<ParsedStatementRowDto> ValidRows,
    List<InvalidStatementRowDto> InvalidRows,
    string? ErrorMessage = null);

public sealed record CurrencySummaryDto(
    string Currency,
    decimal GrossSpending,
    decimal TotalRefunds,
    decimal NetSpending);

public sealed record CategoryBreakdownDto(
    string Category,
    string Currency,
    decimal NetAmount,
    decimal? BudgetLimit,
    decimal? OverrunAmount,
    bool IsOverBudget);

public sealed record SubscriptionProposalDto(
    string ProviderKey,
    string DisplayName,
    decimal TypicalAmount,
    string Currency,
    int ConsecutiveMonthsCount,
    bool HasAnomaly,
    string? AnomalyMessage,
    List<ExpenseTransaction> MatchedTransactions);

public sealed record SubscriptionAlertDto(
    Guid SubscriptionId,
    string Name,
    decimal Amount,
    string Currency,
    DateOnly NextRenewalDate,
    int DaysRemaining,
    string AlertType,
    string Message);

public sealed record MonthlyTrendPointDto(
    string MonthLabel,
    int Year,
    int Month,
    decimal NetTrySpending,
    bool IsSelected);

public sealed record FinanceDashboardDto(
    int SelectedYear,
    int SelectedMonth,
    string SelectedMonthLabel,
    List<CurrencySummaryDto> CurrencySummaries,
    List<CategoryBreakdownDto> CategoryBreakdowns,
    List<MonthlyTrendPointDto> ThreeMonthTrend,
    List<ExpenseTransaction> Transactions,
    List<SubscriptionRecord> Subscriptions,
    List<SubscriptionProposalDto> SubscriptionProposals,
    List<SubscriptionAlertDto> Alerts,
    List<CategoryBudget> Budgets,
    int ActiveSubscriptionCount,
    decimal MonthlyRecurringTryTotal);

public sealed record ManualTransactionRequest(
    string AccountName,
    DateOnly TransactionDate,
    string Description,
    decimal Amount,
    string Currency,
    string Category,
    bool IsRefund);

public sealed record SaveSubscriptionRequest(
    Guid? Id,
    string Name,
    decimal Amount,
    string Currency,
    DateOnly NextRenewalDate,
    int ReminderDaysBefore,
    SubscriptionStatus Status);

public sealed record FinanceOperationResult(
    bool IsSuccess,
    string Message,
    int AffectedCount = 0);

public interface IStatementParserService
{
    Task<StatementPreviewResult> ParseAsync(
        Stream fileStream,
        string fileName,
        long fileSizeBytes,
        string accountName,
        CancellationToken cancellationToken = default);
}

public interface IFinanceService
{
    Task<FinanceDashboardDto> GetDashboardAsync(
        int? year = null,
        int? month = null,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default);

    Task<StatementPreviewResult> PreviewStatementAsync(
        Stream fileStream,
        string fileName,
        long fileSizeBytes,
        string accountName,
        CancellationToken cancellationToken = default);

    Task<FinanceOperationResult> CommitPreviewAsync(
        string accountName,
        string fileName,
        string fileHash,
        IReadOnlyList<ParsedStatementRowDto> approvedValidRows,
        CancellationToken cancellationToken = default);

    Task<FinanceOperationResult> AddManualTransactionAsync(
        ManualTransactionRequest request,
        CancellationToken cancellationToken = default);

    Task<FinanceOperationResult> UpdateTransactionCategoryAsync(
        Guid transactionId,
        string newCategory,
        CancellationToken cancellationToken = default);

    Task<FinanceOperationResult> DeleteTransactionAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default);

    Task<FinanceOperationResult> SetCategoryBudgetAsync(
        string category,
        decimal monthlyLimit,
        string currency = "TRY",
        CancellationToken cancellationToken = default);

    Task<FinanceOperationResult> SaveSubscriptionAsync(
        SaveSubscriptionRequest request,
        CancellationToken cancellationToken = default);

    Task<FinanceOperationResult> ApproveSubscriptionProposalAsync(
        string providerKey,
        string displayName,
        decimal amount,
        string currency,
        DateOnly nextRenewalDate,
        int reminderDaysBefore = 3,
        CancellationToken cancellationToken = default);

    Task<FinanceOperationResult> LoadSampleDataAsync(
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default);
}
