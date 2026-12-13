using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MyLifeHub.Application.Modules.Finance;
using MyLifeHub.Domain.Modules.Finance;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 2 (Hafta 2): Finans ve Üyelik Yönetimi (FR-FIN-01 .. FR-FIN-08)
/// </summary>
[Authorize]
public class FinanceController : Controller
{
    private readonly IFinanceService _financeService;

    public FinanceController(IFinanceService financeService)
    {
        _financeService = financeService;
    }

    [HttpGet]
    public async Task<IActionResult> Index(int? year = null, int? month = null, CancellationToken cancellationToken = default)
    {
        ViewData["ActiveTab"] = "Finance";
        var model = await _financeService.GetDashboardAsync(year, month, null, cancellationToken);

        if (TempData["FinancePreviewJson"] is string previewJson)
        {
            ViewData["StatementPreview"] = JsonSerializer.Deserialize<StatementPreviewResult>(previewJson);
        }

        ViewData["Feedback"] = TempData["FinanceFeedback"] as string;
        ViewData["IsError"] = TempData["FinanceError"] as bool? ?? false;
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(22 * 1024 * 1024)]
    public async Task<IActionResult> PreviewStatement(IFormFile? statementFile, string accountName = "Ana Kart", CancellationToken cancellationToken = default)
    {
        if (statementFile is null || statementFile.Length == 0)
        {
            TempData["FinanceFeedback"] = "Lütfen önizlemek için bir CSV, Excel (.xlsx) veya PDF ekstre dosyası seçin.";
            TempData["FinanceError"] = true;
            return RedirectToAction(nameof(Index));
        }

        await using var stream = statementFile.OpenReadStream();
        var preview = await _financeService.PreviewStatementAsync(stream, statementFile.FileName, statementFile.Length, accountName, cancellationToken);

        if (!preview.IsSuccess)
        {
            TempData["FinanceFeedback"] = preview.ErrorMessage;
            TempData["FinanceError"] = true;
            return RedirectToAction(nameof(Index));
        }

        TempData["FinancePreviewJson"] = JsonSerializer.Serialize(preview);
        TempData["FinanceFeedback"] = $"'{preview.FileName}' önizlendi: {preview.ValidRows.Count} geçerli, {preview.InvalidRows.Count} geçersiz satır.";
        TempData["FinanceError"] = false;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CommitPreview(string accountName, string fileName, string fileHash, string validRowsJson, CancellationToken cancellationToken = default)
    {
        var rows = string.IsNullOrWhiteSpace(validRowsJson)
            ? []
            : (JsonSerializer.Deserialize<List<ParsedStatementRowDto>>(validRowsJson) ?? []);

        var res = await _financeService.CommitPreviewAsync(accountName, fileName, fileHash, rows, cancellationToken);
        TempData["FinanceFeedback"] = res.Message;
        TempData["FinanceError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddTransaction(ManualTransactionRequest request, CancellationToken cancellationToken = default)
    {
        var res = await _financeService.AddManualTransactionAsync(request, cancellationToken);
        TempData["FinanceFeedback"] = res.Message;
        TempData["FinanceError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { year = request.TransactionDate.Year, month = request.TransactionDate.Month });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateCategory(Guid transactionId, string newCategory, int year, int month, CancellationToken cancellationToken = default)
    {
        var res = await _financeService.UpdateTransactionCategoryAsync(transactionId, newCategory, cancellationToken);
        TempData["FinanceFeedback"] = res.Message;
        TempData["FinanceError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { year, month });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteTransaction(Guid transactionId, int year, int month, CancellationToken cancellationToken = default)
    {
        var res = await _financeService.DeleteTransactionAsync(transactionId, cancellationToken);
        TempData["FinanceFeedback"] = res.Message;
        TempData["FinanceError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { year, month });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetBudget(string category, decimal monthlyLimit, string currency = "TRY", int? year = null, int? month = null, CancellationToken cancellationToken = default)
    {
        var res = await _financeService.SetCategoryBudgetAsync(category, monthlyLimit, currency, cancellationToken);
        TempData["FinanceFeedback"] = res.Message;
        TempData["FinanceError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index), new { year, month });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSubscription(SaveSubscriptionRequest request, CancellationToken cancellationToken = default)
    {
        var res = await _financeService.SaveSubscriptionAsync(request, cancellationToken);
        TempData["FinanceFeedback"] = res.Message;
        TempData["FinanceError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveProposal(string providerKey, string displayName, decimal amount, string currency, DateOnly nextRenewalDate, int reminderDaysBefore = 3, CancellationToken cancellationToken = default)
    {
        var res = await _financeService.ApproveSubscriptionProposalAsync(providerKey, displayName, amount, currency, nextRenewalDate, reminderDaysBefore, cancellationToken);
        TempData["FinanceFeedback"] = res.Message;
        TempData["FinanceError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> LoadSample(CancellationToken cancellationToken = default)
    {
        var res = await _financeService.LoadSampleDataAsync(null, cancellationToken);
        TempData["FinanceFeedback"] = res.Message;
        TempData["FinanceError"] = !res.IsSuccess;
        return RedirectToAction(nameof(Index));
    }
}
