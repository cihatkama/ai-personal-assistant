using System.Diagnostics;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Calendar;
using MyLifeHub.Application.Modules.Dashboard;
using MyLifeHub.Application.Modules.Finance;
using MyLifeHub.Application.Modules.Social;
using MyLifeHub.Application.Modules.Website;
using MyLifeHub.Web.Models;

namespace MyLifeHub.Web.Controllers;

[Authorize]
public class HomeController : Controller
{
    private static readonly CultureInfo TrCulture = new("tr-TR");
    private readonly UserProfileOptions _userProfile;
    private readonly ICalendarService _calendarService;
    private readonly IFinanceService _financeService;
    private readonly ISocialService _socialService;
    private readonly IWebsiteStudioService _websiteService;

    public HomeController(
        IOptions<UserProfileOptions> userProfile,
        ICalendarService calendarService,
        IFinanceService financeService,
        ISocialService socialService,
        IWebsiteStudioService websiteService)
    {
        _userProfile = userProfile.Value;
        _calendarService = calendarService;
        _financeService = financeService;
        _socialService = socialService;
        _websiteService = websiteService;
    }

    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        ViewData["ActiveTab"] = "Home";

        var tz = _userProfile.ResolveTimeZone();
        var nowLocal = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz);
        var today = DateOnly.FromDateTime(nowLocal.DateTime);

        var calendar = await _calendarService.GetCalendarViewAsync(today, "week", null, tz.Id, cancellationToken);
        var finance = await _financeService.GetDashboardAsync(today.Year, today.Month, today, cancellationToken);
        var social = await _socialService.GetDashboardAsync(today, cancellationToken);
        var website = await _websiteService.GetStudioStateAsync(cancellationToken);

        var agenda = calendar.Events
            .Take(5)
            .Select(e => new AgendaItemDto(
                $"{e.StartLocal.ToString("ddd dd MMM · HH:mm", TrCulture)}",
                e.Title,
                e.CategoryLabel))
            .ToList();

        var pendingActions = new List<ActionItemDto>();

        var pendingWebProposal = website.ShareableRecords.FirstOrDefault(r => r.IsShareable && !r.IsAppliedToDraft);
        if (pendingWebProposal is not null)
        {
            pendingActions.Add(new ActionItemDto(
                pendingWebProposal.Title,
                "Profesyonel profil · Yayın taslağı",
                "Website",
                "web"));
        }

        foreach (var alert in finance.Alerts.Take(2))
        {
            pendingActions.Add(new ActionItemDto(
                alert.Name,
                alert.Message,
                "Finance",
                "finance"));
        }

        foreach (var bud in finance.CategoryBreakdowns.Where(b => b.IsOverBudget).Take(1))
        {
            pendingActions.Add(new ActionItemDto(
                $"{bud.Category} bütçe aşımı",
                $"{bud.OverrunAmount!.Value.ToString("N2", TrCulture)} {bud.Currency} aşım · Toplam {bud.NetAmount.ToString("N2", TrCulture)} {bud.Currency}",
                "Finance",
                "finance"));
        }

        foreach (var due in social.DueNotifications.Take(2))
        {
            pendingActions.Add(new ActionItemDto(
                due.Title,
                $"{due.ContactFullName} · {due.OccurrenceDate.ToString("dd MMMM", TrCulture)} ({due.DaysRemaining} gün)",
                "Social",
                "social"));
        }

        var model = new DashboardSummaryDto(
            UserFirstName: _userProfile.FirstName,
            UserFullName: _userProfile.GetDisplayFullName(),
            CurrentDate: nowLocal,
            WeeklyEventCount: calendar.Events.Count,
            MonthlyRenewalCount: finance.Alerts.Count,
            UpcomingImportantDateCount: social.Upcoming30Days.Count,
            WeeklyAgenda: agenda,
            PendingActions: pendingActions);

        return View(model);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
