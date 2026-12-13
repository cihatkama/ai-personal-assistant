using System.IO.Compression;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MyLifeHub.Application.Common.Interfaces;
using MyLifeHub.Application.Modules.Finance;
using MyLifeHub.Domain.Modules.Finance;
using MyLifeHub.Infrastructure.Finance;
using MyLifeHub.Infrastructure.Persistence;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace MyLifeHub.Tests.Module2;

/// <summary>
/// Modül 2 (FR-FIN-01 .. FR-FIN-08 ve KT-03) otomatik birim ve entegrasyon testleri.
/// </summary>
public sealed class FinanceTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly MyLifeHubDbContext _db;
    private readonly TestUser _user = new("fin-user-1");
    private readonly StatementParserService _parser = new();
    private readonly EfFinanceService _sut;

    public FinanceTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<MyLifeHubDbContext>().UseSqlite(_connection).Options;
        _db = new MyLifeHubDbContext(options);
        _db.Database.EnsureCreated();

        _sut = new EfFinanceService(_db, _user, _parser);
    }

    [Fact]
    public async Task FR_FIN_01_CsvAndXlsxPreview_ReportsInvalidRowNumberAndReason_AndAllowsValidCommit()
    {
        var csv = """
            Tarih;Açıklama;Tutar;ParaBirimi;Tür
            15.11.2026;Migros Market;450,50;TRY;Harcama
            99.99.2026;Hatalı Satır;120,00;TRY;Harcama
            16.11.2026;Udemy Kursu;300,00;TRY;Harcama
            """;
        var csvBytes = Encoding.UTF8.GetBytes(csv);
        using var csvStream = new MemoryStream(csvBytes);

        var preview = await _sut.PreviewStatementAsync(csvStream, "ekstre.csv", csvBytes.Length, "Ana Kart");

        Assert.True(preview.IsSuccess);
        Assert.Equal(2, preview.ValidRows.Count);
        Assert.Single(preview.InvalidRows);
        Assert.Equal(3, preview.InvalidRows[0].RowNumber);
        Assert.Contains("tarih", preview.InvalidRows[0].ErrorReason, StringComparison.OrdinalIgnoreCase);

        // Excel (.xlsx) testi
        using var xlsxStream = CreateTestXlsx(
        [
            ["Tarih", "Açıklama", "Tutar", "ParaBirimi"],
            ["18.11.2026", "Opet Yakıt", "600", "TRY"],
            ["gecersiz", "Bozuk", "100", "TRY"]
        ]);

        var xlsxPreview = await _sut.PreviewStatementAsync(xlsxStream, "ekstre.xlsx", xlsxStream.Length, "Ana Kart");
        Assert.True(xlsxPreview.IsSuccess);
        Assert.Single(xlsxPreview.ValidRows);
        Assert.Single(xlsxPreview.InvalidRows);
        Assert.Equal(3, xlsxPreview.InvalidRows[0].RowNumber);
    }

    [Fact]
    public async Task FR_FIN_02_DuplicateStatementImportToSameAccount_DoesNotDuplicateTransactions()
    {
        var csv = "Tarih;Açıklama;Tutar;ParaBirimi\n10.11.2026;Market;500;TRY\n11.11.2026;Eğitim;300;TRY";
        var bytes = Encoding.UTF8.GetBytes(csv);

        using var s1 = new MemoryStream(bytes);
        var p1 = await _sut.PreviewStatementAsync(s1, "ekim.csv", bytes.Length, "Kart-1");
        var c1 = await _sut.CommitPreviewAsync(p1.AccountName, p1.FileName, p1.FileHash, p1.ValidRows);

        Assert.True(c1.IsSuccess);
        Assert.Equal(2, c1.AffectedCount);

        using var s2 = new MemoryStream(bytes);
        var p2 = await _sut.PreviewStatementAsync(s2, "ekim.csv", bytes.Length, "Kart-1");
        Assert.True(p2.IsDuplicateFileForAccount);

        var c2 = await _sut.CommitPreviewAsync(p2.AccountName, p2.FileName, p2.FileHash, p2.ValidRows);
        Assert.False(c2.IsSuccess);
        Assert.Equal(2, await _db.ExpenseTransactions.CountAsync());
    }

    [Fact]
    public async Task FR_FIN_03_CategoryChangeUpdatesBothCategoryTotalsAccurately()
    {
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Ana Kart", new DateOnly(2026, 11, 5), "Migros Market", 500m, "TRY", "", false));
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Ana Kart", new DateOnly(2026, 11, 6), "Kitap Kırtasiye", 200m, "TRY", "Eğitim", false));

        var before = await _sut.GetDashboardAsync(2026, 11);
        var marketTx = before.Transactions.First(t => t.Description == "Migros Market");
        Assert.Equal("Market", marketTx.Category);

        // Market işlemini Eğitim olarak değiştir
        var upd = await _sut.UpdateTransactionCategoryAsync(marketTx.Id, "Eğitim");
        Assert.True(upd.IsSuccess);

        var after = await _sut.GetDashboardAsync(2026, 11);
        Assert.DoesNotContain(after.CategoryBreakdowns, c => c.Category == "Market");
        var egitim = after.CategoryBreakdowns.Single(c => c.Category == "Eğitim");
        Assert.Equal(700m, egitim.NetAmount);
    }

    [Fact]
    public async Task FR_FIN_04_SeparatesSpendingAndRefundsAndCalculatesNetPerCurrency()
    {
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Ana Kart", new DateOnly(2026, 11, 10), "Alışveriş", 1000m, "TRY", "Market", false));
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Ana Kart", new DateOnly(2026, 11, 12), "İade İşlemi", 200m, "TRY", "Market", true));
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Ana Kart", new DateOnly(2026, 11, 15), "Cloud USD", 20m, "USD", "Diğer", false));

        var dash = await _sut.GetDashboardAsync(2026, 11);

        var trySum = dash.CurrencySummaries.Single(c => c.Currency == "TRY");
        Assert.Equal(1000m, trySum.GrossSpending);
        Assert.Equal(200m, trySum.TotalRefunds);
        Assert.Equal(800m, trySum.NetSpending);

        var usdSum = dash.CurrencySummaries.Single(c => c.Currency == "USD");
        Assert.Equal(20m, usdSum.NetSpending);
    }

    [Fact]
    public async Task FR_FIN_05_And_KT_03_ThreeConsecutiveMonthsDetectsProposalAndAnomalyWithoutAutoIncreasingActiveCount()
    {
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Kart", new DateOnly(2026, 9, 27), "Aile Video Üyeliği", 249m, "TRY", "Üyelikler", false));
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Kart", new DateOnly(2026, 10, 27), "Aile Video Üyeliği", 249m, "TRY", "Üyelikler", false));
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Kart", new DateOnly(2026, 11, 27), "Aile Video Üyeliği", 399m, "TRY", "Üyelikler", false)); // anomali

        var beforeApprove = await _sut.GetDashboardAsync(2026, 11);
        Assert.Equal(0, beforeApprove.ActiveSubscriptionCount); // Kullanıcı onaylamadan artmaz!
        var proposal = Assert.Single(beforeApprove.SubscriptionProposals);
        Assert.Equal(3, proposal.ConsecutiveMonthsCount);
        Assert.Equal(3, proposal.MatchedTransactions.Count);
        Assert.True(proposal.HasAnomaly);

        // KT-03: Onaylanan üyeliğe yenileme tarihi girilir ve 3 gün önce bildirim üretir
        var approveRes = await _sut.ApproveSubscriptionProposalAsync(
            proposal.ProviderKey,
            "Aile Video Üyeliği",
            249m,
            "TRY",
            new DateOnly(2026, 11, 30),
            reminderDaysBefore: 3);

        Assert.True(approveRes.IsSuccess);

        var afterApprove = await _sut.GetDashboardAsync(2026, 11, new DateOnly(2026, 11, 27));
        Assert.Equal(1, afterApprove.ActiveSubscriptionCount);
        Assert.Contains(afterApprove.Alerts, a => a.Name == "Aile Video Üyeliği" && a.AlertType == "Renewal");
    }

    [Fact]
    public async Task FR_FIN_06_CancelledSubscriptionProducesNoFutureAlerts()
    {
        await _sut.SaveSubscriptionAsync(new SaveSubscriptionRequest(
            null, "Bulut Depolama", 129m, "TRY", new DateOnly(2026, 11, 30), 3, SubscriptionStatus.Active));

        var activeDash = await _sut.GetDashboardAsync(2026, 11, new DateOnly(2026, 11, 27));
        Assert.Single(activeDash.Alerts);

        var sub = activeDash.Subscriptions.Single();
        await _sut.SaveSubscriptionAsync(new SaveSubscriptionRequest(
            sub.Id, sub.Name, sub.Amount, sub.Currency, sub.NextRenewalDate, sub.ReminderDaysBefore, SubscriptionStatus.Cancelled));

        var cancelledDash = await _sut.GetDashboardAsync(2026, 11, new DateOnly(2026, 11, 27));
        Assert.Empty(cancelledDash.Alerts);
    }

    [Fact]
    public async Task FR_FIN_07_CategoryBudgetOverrunCalculatesExactExcess()
    {
        await _sut.SetCategoryBudgetAsync("Market", 4000m, "TRY");
        await _sut.AddManualTransactionAsync(new ManualTransactionRequest("Kart", new DateOnly(2026, 11, 15), "Market Fişi", 4250m, "TRY", "Market", false));

        var dash = await _sut.GetDashboardAsync(2026, 11);
        var market = dash.CategoryBreakdowns.Single(c => c.Category == "Market");

        Assert.True(market.IsOverBudget);
        Assert.Equal(4250m, market.NetAmount);
        Assert.Equal(250m, market.OverrunAmount);
    }

    [Fact]
    public async Task FR_FIN_08_BankPdfStatementParsingMatchesAmountsAndDates()
    {
        var pdfBytes = CreateBankStatementPdf(
        [
            "ORNEK BANKA KART EKSTRESI",
            "10.11.2026 MIGROS MARKET -450,00 TL",
            "12.11.2026 UDEMY IADE +150,00 TL",
            "14.11.2026 CLOUD SERVIS -20,00 USD"
        ]);

        using var ms = new MemoryStream(pdfBytes);
        var preview = await _sut.PreviewStatementAsync(ms, "banka-ekstresi.pdf", pdfBytes.Length, "Banka Kartım");

        Assert.True(preview.IsSuccess);
        Assert.Equal(3, preview.ValidRows.Count);
        Assert.Equal(new DateOnly(2026, 11, 10), preview.ValidRows[0].TransactionDate);
        Assert.Equal(450m, preview.ValidRows[0].Amount);
        Assert.False(preview.ValidRows[0].IsRefund);

        Assert.Equal(150m, preview.ValidRows[1].Amount);
        Assert.True(preview.ValidRows[1].IsRefund);

        Assert.Equal(20m, preview.ValidRows[2].Amount);
        Assert.Equal("USD", preview.ValidRows[2].Currency);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private static MemoryStream CreateTestXlsx(string[][] rows)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");
        for (var r = 0; r < rows.Length; r++)
        {
            sb.Append($"""<row r="{r + 1}">""");
            for (var c = 0; c < rows[r].Length; c++)
            {
                var colLetter = (char)('A' + c);
                var val = System.Security.SecurityElement.Escape(rows[r][c]);
                sb.Append($"""<c r="{colLetter}{r + 1}" t="inlineStr"><is><t>{val}</t></is></c>""");
            }
            sb.Append("</row>");
        }
        sb.Append("</sheetData></worksheet>");

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = zip.CreateEntry("xl/worksheets/sheet1.xml");
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(sb.ToString());
        }
        ms.Position = 0;
        return ms;
    }

    private static byte[] CreateBankStatementPdf(string[] lines)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        var page = builder.AddPage(595, 842);
        double y = 780;
        foreach (var line in lines)
        {
            page.AddText(line, 11, new PdfPoint(40, y), font);
            y -= 22;
        }
        return builder.Build();
    }

    private sealed class TestUser(string userId) : ICurrentUserService
    {
        public string UserId => userId;
        public bool IsAuthenticated => true;
    }
}
