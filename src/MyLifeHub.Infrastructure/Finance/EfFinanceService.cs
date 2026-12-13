using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Modules.Finance;
using MyLifeHub.Domain.Modules.Finance;
using MyLifeHub.Infrastructure.Persistence;

namespace MyLifeHub.Infrastructure.Finance;

/// <summary>
/// Modül 2 (FR-FIN-01 .. FR-FIN-08 & KT-03):
/// Ekstre önizleme/içe aktarma, mükerrer önleme, kategori düzeltme, para birimi bazlı net harcama,
/// 3 ardışık dönem üyelik/anomali tespiti, hatırlatmalar ve kategori bütçe aşım uyarıları.
/// </summary>
public sealed partial class EfFinanceService : IFinanceService
{
    private static readonly CultureInfo TrCulture = new("tr-TR");

    private readonly MyLifeHubDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly IStatementParserService _statementParser;

    public EfFinanceService(
        MyLifeHubDbContext db,
        ICurrentUserService currentUser,
        IStatementParserService statementParser)
    {
        _db = db;
        _currentUser = currentUser;
        _statementParser = statementParser;
    }

    public async Task<FinanceDashboardDto> GetDashboardAsync(
        int? year = null,
        int? month = null,
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.Now);
        var ownerId = _currentUser.UserId;

        var allTx = await _db.ExpenseTransactions
            .AsNoTracking()
            .Where(t => t.OwnerUserId == ownerId && !t.IsDeleted)
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        var targetDate = (year.HasValue && month.HasValue)
            ? new DateOnly(year.Value, month.Value, 1)
            : (allTx.Count > 0 ? new DateOnly(allTx[0].TransactionDate.Year, allTx[0].TransactionDate.Month, 1) : new DateOnly(today.Year, today.Month, 1));

        var selectedMonthTx = allTx
            .Where(t => t.TransactionDate.Year == targetDate.Year && t.TransactionDate.Month == targetDate.Month)
            .ToList();

        // FR-FIN-04: Para birimi bazında harcama, iade ve net harcama
        var currencySummaries = selectedMonthTx
            .GroupBy(t => t.Currency, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var gross = g.Where(x => !x.IsRefund).Sum(x => x.Amount);
                var refunds = g.Where(x => x.IsRefund).Sum(x => x.Amount);
                return new CurrencySummaryDto(g.Key.ToUpperInvariant(), gross, refunds, gross - refunds);
            })
            .OrderByDescending(s => s.Currency == "TRY")
            .ThenBy(s => s.Currency)
            .ToList();

        var budgets = await _db.CategoryBudgets
            .AsNoTracking()
            .Where(b => b.OwnerUserId == ownerId && !b.IsDeleted)
            .OrderBy(b => b.Category)
            .ToListAsync(cancellationToken);

        // FR-FIN-07: Kategori bazlı net harcama + bütçe aşım hesabı
        var categoryGroups = selectedMonthTx
            .GroupBy(t => new { t.Category, Currency = t.Currency.ToUpperInvariant() })
            .Select(g =>
            {
                var net = g.Where(x => !x.IsRefund).Sum(x => x.Amount) - g.Where(x => x.IsRefund).Sum(x => x.Amount);
                var budget = budgets.FirstOrDefault(b =>
                    string.Equals(b.Category, g.Key.Category, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(b.Currency, g.Key.Currency, StringComparison.OrdinalIgnoreCase));

                decimal? overrun = budget is not null && net > budget.MonthlyLimit ? net - budget.MonthlyLimit : null;
                return new CategoryBreakdownDto(
                    g.Key.Category,
                    g.Key.Currency,
                    net,
                    budget?.MonthlyLimit,
                    overrun,
                    overrun.HasValue);
            })
            .OrderByDescending(c => c.IsOverBudget)
            .ThenByDescending(c => c.NetAmount)
            .ToList();

        // 3 aylık trend grafiği
        var trend = new List<MonthlyTrendPointDto>();
        for (var offset = -2; offset <= 0; offset++)
        {
            var dt = targetDate.AddMonths(offset);
            var tryNet = allTx
                .Where(t => t.TransactionDate.Year == dt.Year && t.TransactionDate.Month == dt.Month && string.Equals(t.Currency, "TRY", StringComparison.OrdinalIgnoreCase))
                .Sum(t => t.IsRefund ? -t.Amount : t.Amount);
            trend.Add(new MonthlyTrendPointDto(
                dt.ToString("MMM yyyy", TrCulture),
                dt.Year,
                dt.Month,
                Math.Max(0, tryNet),
                dt.Year == targetDate.Year && dt.Month == targetDate.Month));
        }

        var subscriptions = await _db.Subscriptions
            .AsNoTracking()
            .Where(s => s.OwnerUserId == ownerId && !s.IsDeleted)
            .OrderBy(s => s.Status)
            .ThenBy(s => s.NextRenewalDate)
            .ToListAsync(cancellationToken);

        // FR-FIN-05: 3 ardışık dönem tekrarlayan ödeme & anomali tespiti
        var proposals = DetectRecurringProposals(allTx, subscriptions);

        // FR-FIN-06: Aktif üyelik yenileme ve anomali bildirimleri (İptal edilenler uyarı üretmez!)
        var alerts = BuildSubscriptionAlerts(subscriptions, today);

        var activeSubs = subscriptions.Where(s => s.Status == SubscriptionStatus.Active).ToList();
        var monthlyRecurringTry = activeSubs
            .Where(s => string.Equals(s.Currency, "TRY", StringComparison.OrdinalIgnoreCase))
            .Sum(s => s.Amount);

        return new FinanceDashboardDto(
            targetDate.Year,
            targetDate.Month,
            targetDate.ToString("MMMM yyyy", TrCulture),
            currencySummaries,
            categoryGroups,
            trend,
            selectedMonthTx,
            subscriptions,
            proposals,
            alerts,
            budgets,
            activeSubs.Count,
            monthlyRecurringTry);
    }

    public async Task<StatementPreviewResult> PreviewStatementAsync(
        Stream fileStream,
        string fileName,
        long fileSizeBytes,
        string accountName,
        CancellationToken cancellationToken = default)
    {
        var result = await _statementParser.ParseAsync(fileStream, fileName, fileSizeBytes, accountName, cancellationToken);
        if (!result.IsSuccess) return result;

        var ownerId = _currentUser.UserId;
        var isDuplicate = await _db.StatementImports.AnyAsync(
            i => i.OwnerUserId == ownerId && !i.IsDeleted
                 && i.AccountName == result.AccountName
                 && i.FileHash == result.FileHash,
            cancellationToken);

        return result with { IsDuplicateFileForAccount = isDuplicate };
    }

    public async Task<FinanceOperationResult> CommitPreviewAsync(
        string accountName,
        string fileName,
        string fileHash,
        IReadOnlyList<ParsedStatementRowDto> approvedValidRows,
        CancellationToken cancellationToken = default)
    {
        var cleanAccount = string.IsNullOrWhiteSpace(accountName) ? "Varsayılan Hesap" : accountName.Trim();
        var ownerId = _currentUser.UserId;

        if (approvedValidRows.Count == 0)
        {
            return new FinanceOperationResult(false, "Aktarılacak geçerli işlem satırı bulunamadı.");
        }

        await using var tx = await _db.Database.BeginTransactionAsync(cancellationToken);

        // FR-FIN-02: Aynı dosyanın aynı hesaba ikinci kez aktarılmasını engelle
        var alreadyImported = await _db.StatementImports.AnyAsync(
            i => i.OwnerUserId == ownerId && !i.IsDeleted
                 && i.AccountName == cleanAccount
                 && i.FileHash == fileHash,
            cancellationToken);

        if (alreadyImported)
        {
            return new FinanceOperationResult(false, $"Bu ekstre dosyası '{cleanAccount}' hesabına daha önce aktarılmış; mükerrer kayıt oluşturulmadı (FR-FIN-02).", 0);
        }

        var existingFingerprints = await _db.ExpenseTransactions
            .Where(t => t.OwnerUserId == ownerId && !t.IsDeleted && t.AccountName == cleanAccount && t.RowFingerprint != null)
            .Select(t => t.RowFingerprint!)
            .ToHashSetAsync(cancellationToken);

        var addedCount = 0;
        foreach (var row in approvedValidRows)
        {
            var fp = string.IsNullOrWhiteSpace(row.RowFingerprint)
                ? StatementParserService.ComputeFingerprint(row.TransactionDate, row.Description, row.Amount, row.Currency, row.IsRefund)
                : row.RowFingerprint;

            if (!existingFingerprints.Add(fp))
            {
                continue;
            }

            _db.ExpenseTransactions.Add(new ExpenseTransaction
            {
                OwnerUserId = ownerId,
                AccountName = cleanAccount,
                TransactionDate = row.TransactionDate,
                Description = row.Description.Trim(),
                Amount = row.Amount,
                Currency = row.Currency.ToUpperInvariant(),
                Category = string.IsNullOrWhiteSpace(row.SuggestedCategory) ? "Diğer" : row.SuggestedCategory.Trim(),
                IsRefund = row.IsRefund,
                SourceStatementHash = fileHash,
                RowFingerprint = fp
            });
            addedCount++;
        }

        _db.StatementImports.Add(new StatementImportRecord
        {
            OwnerUserId = ownerId,
            AccountName = cleanAccount,
            FileName = Path.GetFileName(fileName),
            FileHash = fileHash,
            ImportedRowCount = addedCount
        });

        await _db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        return new FinanceOperationResult(true, $"{addedCount} geçerli işlem '{cleanAccount}' hesabına aktarıldı.", addedCount);
    }

    public async Task<FinanceOperationResult> AddManualTransactionAsync(
        ManualTransactionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Description) || request.Amount <= 0)
        {
            return new FinanceOperationResult(false, "Açıklama ve sıfırdan büyük bir tutar zorunludur.");
        }

        var ownerId = _currentUser.UserId;
        var cleanDesc = request.Description.Trim();
        var cleanCategory = string.IsNullOrWhiteSpace(request.Category)
            ? StatementParserService.SuggestCategory(cleanDesc)
            : request.Category.Trim();
        var cleanCurrency = string.IsNullOrWhiteSpace(request.Currency) ? "TRY" : request.Currency.Trim().ToUpperInvariant();
        var cleanAccount = string.IsNullOrWhiteSpace(request.AccountName) ? "Varsayılan Hesap" : request.AccountName.Trim();

        _db.ExpenseTransactions.Add(new ExpenseTransaction
        {
            OwnerUserId = ownerId,
            AccountName = cleanAccount,
            TransactionDate = request.TransactionDate,
            Description = cleanDesc,
            Amount = request.Amount,
            Currency = cleanCurrency,
            Category = cleanCategory,
            IsRefund = request.IsRefund,
            RowFingerprint = StatementParserService.ComputeFingerprint(request.TransactionDate, cleanDesc, request.Amount, cleanCurrency, request.IsRefund)
        });

        await _db.SaveChangesAsync(cancellationToken);
        return new FinanceOperationResult(true, $"'{cleanDesc}' işlemi kaydedildi.", 1);
    }

    public async Task<FinanceOperationResult> UpdateTransactionCategoryAsync(
        Guid transactionId,
        string newCategory,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(newCategory))
        {
            return new FinanceOperationResult(false, "Kategori boş olamaz.");
        }

        var ownerId = _currentUser.UserId;
        var item = await _db.ExpenseTransactions.FirstOrDefaultAsync(
            t => t.Id == transactionId && t.OwnerUserId == ownerId && !t.IsDeleted,
            cancellationToken);

        if (item is null)
        {
            return new FinanceOperationResult(false, "İşlem kaydı bulunamadı.");
        }

        item.Category = newCategory.Trim();
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        return new FinanceOperationResult(true, $"'{item.Description}' kategorisi '{item.Category}' olarak güncellendi.");
    }

    public async Task<FinanceOperationResult> DeleteTransactionAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var item = await _db.ExpenseTransactions.FirstOrDefaultAsync(
            t => t.Id == transactionId && t.OwnerUserId == ownerId && !t.IsDeleted,
            cancellationToken);

        if (item is null)
        {
            return new FinanceOperationResult(false, "İşlem bulunamadı.");
        }

        item.IsDeleted = true;
        item.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return new FinanceOperationResult(true, "İşlem silindi.");
    }

    public async Task<FinanceOperationResult> SetCategoryBudgetAsync(
        string category,
        decimal monthlyLimit,
        string currency = "TRY",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(category) || monthlyLimit <= 0)
        {
            return new FinanceOperationResult(false, "Geçerli bir kategori ve sıfırdan büyük bütçe limiti girin.");
        }

        var ownerId = _currentUser.UserId;
        var cleanCat = category.Trim();
        var cleanCurr = string.IsNullOrWhiteSpace(currency) ? "TRY" : currency.Trim().ToUpperInvariant();

        var existing = await _db.CategoryBudgets.FirstOrDefaultAsync(
            b => b.OwnerUserId == ownerId && b.Category == cleanCat && b.Currency == cleanCurr,
            cancellationToken);

        if (existing is null)
        {
            _db.CategoryBudgets.Add(new CategoryBudget
            {
                OwnerUserId = ownerId,
                Category = cleanCat,
                MonthlyLimit = monthlyLimit,
                Currency = cleanCurr
            });
        }
        else
        {
            existing.IsDeleted = false;
            existing.MonthlyLimit = monthlyLimit;
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new FinanceOperationResult(true, $"'{cleanCat}' için aylık {monthlyLimit.ToString("N2", TrCulture)} {cleanCurr} bütçe kaydedildi.");
    }

    public async Task<FinanceOperationResult> SaveSubscriptionAsync(
        SaveSubscriptionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Amount <= 0)
        {
            return new FinanceOperationResult(false, "Üyelik adı ve tutarı zorunludur.");
        }

        var ownerId = _currentUser.UserId;
        var cleanName = request.Name.Trim();
        var providerKey = NormalizeProviderKey(cleanName);
        var cleanCurr = string.IsNullOrWhiteSpace(request.Currency) ? "TRY" : request.Currency.Trim().ToUpperInvariant();

        SubscriptionRecord? sub = null;
        if (request.Id is Guid id && id != Guid.Empty)
        {
            sub = await _db.Subscriptions.FirstOrDefaultAsync(
                s => s.Id == id && s.OwnerUserId == ownerId && !s.IsDeleted,
                cancellationToken);
        }

        if (sub is null)
        {
            sub = new SubscriptionRecord
            {
                OwnerUserId = ownerId,
                Name = cleanName,
                ProviderKey = providerKey,
                Amount = request.Amount,
                Currency = cleanCurr,
                NextRenewalDate = request.NextRenewalDate,
                ReminderDaysBefore = Math.Clamp(request.ReminderDaysBefore, 0, 60),
                Status = request.Status
            };
            _db.Subscriptions.Add(sub);
        }
        else
        {
            sub.Name = cleanName;
            sub.ProviderKey = providerKey;
            sub.Amount = request.Amount;
            sub.Currency = cleanCurr;
            sub.NextRenewalDate = request.NextRenewalDate;
            sub.ReminderDaysBefore = Math.Clamp(request.ReminderDaysBefore, 0, 60);
            sub.Status = request.Status;
            sub.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new FinanceOperationResult(true, $"'{sub.Name}' üyeliği kaydedildi.");
    }

    public async Task<FinanceOperationResult> ApproveSubscriptionProposalAsync(
        string providerKey,
        string displayName,
        decimal amount,
        string currency,
        DateOnly nextRenewalDate,
        int reminderDaysBefore = 3,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId;
        var normalizedKey = NormalizeProviderKey(string.IsNullOrWhiteSpace(providerKey) ? displayName : providerKey);

        var existing = await _db.Subscriptions.FirstOrDefaultAsync(
            s => s.OwnerUserId == ownerId && !s.IsDeleted && s.ProviderKey == normalizedKey,
            cancellationToken);

        if (existing is not null)
        {
            existing.Status = SubscriptionStatus.Active;
            existing.Amount = amount;
            existing.NextRenewalDate = nextRenewalDate;
            existing.ReminderDaysBefore = reminderDaysBefore;
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }
        else
        {
            _db.Subscriptions.Add(new SubscriptionRecord
            {
                OwnerUserId = ownerId,
                Name = displayName.Trim(),
                ProviderKey = normalizedKey,
                Amount = amount,
                Currency = currency.ToUpperInvariant(),
                NextRenewalDate = nextRenewalDate,
                ReminderDaysBefore = Math.Clamp(reminderDaysBefore, 0, 60),
                Status = SubscriptionStatus.Active
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        return new FinanceOperationResult(true, $"'{displayName}' aktif üyelik olarak onaylandı.");
    }

    public async Task<FinanceOperationResult> LoadSampleDataAsync(
        DateOnly? referenceDate = null,
        CancellationToken cancellationToken = default)
    {
        var today = referenceDate ?? DateOnly.FromDateTime(DateTime.Now);
        var m0 = new DateOnly(today.Year, today.Month, 1);
        var m1 = m0.AddMonths(-1);
        var m2 = m0.AddMonths(-2);

        var ownerId = _currentUser.UserId;
        if (await _db.ExpenseTransactions.AnyAsync(t => t.OwnerUserId == ownerId && !t.IsDeleted, cancellationToken))
        {
            return new FinanceOperationResult(false, "Mevcut finans kayıtları zaten bulunuyor.");
        }

        var sampleRows = new List<ExpenseTransaction>
        {
            // 3 ardışık dönemde tekrarlanan üyelik adayı (Aile Video Üyeliği -> 249 TL)
            NewTx(ownerId, m2.AddDays(26), "Aile Video Üyeliği", 249m, "TRY", "Üyelikler", false),
            NewTx(ownerId, m1.AddDays(26), "Aile Video Üyeliği", 249m, "TRY", "Üyelikler", false),
            NewTx(ownerId, m0.AddDays(Math.Min(26, DateTime.DaysInMonth(m0.Year, m0.Month) - 1)), "Aile Video Üyeliği", 249m, "TRY", "Üyelikler", false),

            // 3 ardışık dönem + son ay tutar anomalisi (Bulut Depolama: 129 -> 129 -> 299)
            NewTx(ownerId, m2.AddDays(10), "Bulut Depolama", 129m, "TRY", "Üyelikler", false),
            NewTx(ownerId, m1.AddDays(10), "Bulut Depolama", 129m, "TRY", "Üyelikler", false),
            NewTx(ownerId, m0.AddDays(10), "Bulut Depolama", 299m, "TRY", "Üyelikler", false),

            // Seçili ay harcamaları, iade ve USD
            NewTx(ownerId, m0.AddDays(4), "Migros Market Alışverişi", 4250m, "TRY", "Market", false),
            NewTx(ownerId, m0.AddDays(8), "Online Eğitim Platformu", 1800m, "TRY", "Eğitim", false),
            NewTx(ownerId, m0.AddDays(12), "Eğitim Materyali İade", 200m, "TRY", "Eğitim", true),
            NewTx(ownerId, m0.AddDays(14), "Opet Akaryakıt", 2650m, "TRY", "Ulaşım", false),
            NewTx(ownerId, m0.AddDays(15), "Cloud API Kullanımı", 20m, "USD", "Diğer", false),

            // Önceki aylar toplam denge için
            NewTx(ownerId, m2.AddDays(5), "Market Alışverişi", 8200m, "TRY", "Market", false),
            NewTx(ownerId, m1.AddDays(6), "Market ve Ulaşım", 9400m, "TRY", "Market", false)
        };

        _db.ExpenseTransactions.AddRange(sampleRows);

        _db.CategoryBudgets.Add(new CategoryBudget
        {
            OwnerUserId = ownerId,
            Category = "Market",
            MonthlyLimit = 4000m,
            Currency = "TRY"
        });

        _db.Subscriptions.Add(new SubscriptionRecord
        {
            OwnerUserId = ownerId,
            Name = "Müzik Akışı",
            ProviderKey = "muzik akisi",
            Amount = 99m,
            Currency = "TRY",
            NextRenewalDate = today.AddDays(3),
            ReminderDaysBefore = 3,
            Status = SubscriptionStatus.Active
        });

        await _db.SaveChangesAsync(cancellationToken);
        return new FinanceOperationResult(true, "3 aylık örnek ekstre verileri, bütçe sınırı ve yenileme örneği yüklendi.", sampleRows.Count);
    }

    private static ExpenseTransaction NewTx(string ownerId, DateOnly date, string desc, decimal amount, string currency, string category, bool isRefund) =>
        new()
        {
            OwnerUserId = ownerId,
            AccountName = "Ana Kart",
            TransactionDate = date,
            Description = desc,
            Amount = amount,
            Currency = currency,
            Category = category,
            IsRefund = isRefund,
            RowFingerprint = StatementParserService.ComputeFingerprint(date, desc, amount, currency, isRefund)
        };

    private static List<SubscriptionProposalDto> DetectRecurringProposals(
        List<ExpenseTransaction> allTx,
        List<SubscriptionRecord> existingSubscriptions)
    {
        var activeOrCancelledKeys = existingSubscriptions
            .Select(s => s.ProviderKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var expenses = allTx.Where(t => !t.IsRefund).ToList();
        var groupedByProvider = expenses
            .GroupBy(t => new { Key = NormalizeProviderKey(t.Description), Currency = t.Currency.ToUpperInvariant() })
            .Where(g => !string.IsNullOrWhiteSpace(g.Key.Key) && !activeOrCancelledKeys.Contains(g.Key.Key));

        var proposals = new List<SubscriptionProposalDto>();

        foreach (var group in groupedByProvider)
        {
            var distinctMonths = group
                .Select(t => new YearMonth(t.TransactionDate.Year, t.TransactionDate.Month))
                .Distinct()
                .OrderBy(ym => ym.Year * 12 + ym.Month)
                .ToList();

            var maxConsecutive = LongestConsecutiveRun(distinctMonths);
            if (maxConsecutive < 3) continue;

            var ordered = group.OrderBy(t => t.TransactionDate).ToList();
            var baselineAmounts = ordered.Take(ordered.Count - 1).Select(x => x.Amount).ToList();
            var baselineAvg = baselineAmounts.Count > 0 ? baselineAmounts.Average() : ordered[^1].Amount;
            var latestAmount = ordered[^1].Amount;

            var hasAnomaly = baselineAvg > 0 && Math.Abs(latestAmount - baselineAvg) / baselineAvg >= 0.20m;
            var anomalyMsg = hasAnomaly
                ? $"Son dönem tutarı ({latestAmount:N2} {group.Key.Currency}), önceki dönem ortalamasından ({baselineAvg:N2} {group.Key.Currency}) %20+ farklı."
                : null;

            proposals.Add(new SubscriptionProposalDto(
                group.Key.Key,
                ordered[^1].Description,
                baselineAvg,
                group.Key.Currency,
                maxConsecutive,
                hasAnomaly,
                anomalyMsg,
                ordered));
        }

        return proposals;
    }

    private static int LongestConsecutiveRun(List<YearMonth> sortedMonths)
    {
        if (sortedMonths.Count == 0) return 0;
        var best = 1;
        var current = 1;
        for (var i = 1; i < sortedMonths.Count; i++)
        {
            var prevVal = sortedMonths[i - 1].Year * 12 + sortedMonths[i - 1].Month;
            var curVal = sortedMonths[i].Year * 12 + sortedMonths[i].Month;
            if (curVal == prevVal + 1)
            {
                current++;
                best = Math.Max(best, current);
            }
            else
            {
                current = 1;
            }
        }
        return best;
    }

    private static List<SubscriptionAlertDto> BuildSubscriptionAlerts(List<SubscriptionRecord> subscriptions, DateOnly today)
    {
        var alerts = new List<SubscriptionAlertDto>();

        foreach (var sub in subscriptions.Where(s => s.Status == SubscriptionStatus.Active))
        {
            var daysRemaining = sub.NextRenewalDate.DayNumber - today.DayNumber;

            if (daysRemaining < 0)
            {
                alerts.Add(new SubscriptionAlertDto(
                    sub.Id, sub.Name, sub.Amount, sub.Currency, sub.NextRenewalDate, daysRemaining,
                    "Expired", $"{sub.Name} üyeliğinin yenileme/bitiş tarihi ({sub.NextRenewalDate:dd.MM.yyyy}) geçti."));
            }
            else if (daysRemaining <= sub.ReminderDaysBefore)
            {
                alerts.Add(new SubscriptionAlertDto(
                    sub.Id, sub.Name, sub.Amount, sub.Currency, sub.NextRenewalDate, daysRemaining,
                    "Renewal", $"{sub.Name} ({sub.Amount:N2} {sub.Currency}) yenilemesine {daysRemaining} gün kaldı."));
            }

            if (sub.HasAnomaly && !string.IsNullOrWhiteSpace(sub.AnomalyNote))
            {
                alerts.Add(new SubscriptionAlertDto(
                    sub.Id, sub.Name, sub.Amount, sub.Currency, sub.NextRenewalDate, daysRemaining,
                    "Anomaly", $"{sub.Name}: {sub.AnomalyNote}"));
            }
        }

        return alerts;
    }

    private static string NormalizeProviderKey(string description)
    {
        if (string.IsNullOrWhiteSpace(description)) return string.Empty;
        var lower = description.Trim().ToLower(TrCulture);
        lower = DigitsAndPunctRegex().Replace(lower, " ");
        lower = MultiSpaceRegex().Replace(lower, " ").Trim();
        return lower;
    }

    private readonly record struct YearMonth(int Year, int Month);

    [GeneratedRegex(@"[\d#*/\-_.]+")]
    private static partial Regex DigitsAndPunctRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();
}
