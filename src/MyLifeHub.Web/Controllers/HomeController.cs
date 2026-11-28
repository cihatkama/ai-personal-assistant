using System.Diagnostics;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using MyLifeHub.Application.Common.Options;
using MyLifeHub.Application.Modules.Dashboard;
using MyLifeHub.Web.Models;

namespace MyLifeHub.Web.Controllers;

[Authorize]
public class HomeController : Controller
{
    private readonly UserProfileOptions _userProfile;

    public HomeController(IOptions<UserProfileOptions> userProfile)
    {
        _userProfile = userProfile.Value;
    }

    public IActionResult Index()
    {
        ViewData["ActiveTab"] = "Home";

        var model = new DashboardSummaryDto(
            UserFirstName: _userProfile.FirstName,
            UserFullName: _userProfile.GetDisplayFullName(),
            CurrentDate: DateTimeOffset.Now,
            WeeklyEventCount: 7,
            MonthlyRenewalCount: 2,
            WeeklyAgenda:
            [
                new AgendaItemDto("08.30", "Hafta açılışı", "İş"),
                new AgendaItemDto("14.00", "Bütçe oturumu", "İş"),
                new AgendaItemDto("17.30", "Deniz'in okul gösterisi", "Aile")
            ],
            PendingActions:
            [
                new ActionItemDto("Kamu Verisi Çalıştayı", "Profesyonel profil · Yayın taslağı", "Website", "web"),
                new ActionItemDto("Aile video üyeliği", "27 Kasım · 249 ₺", "Finance", "finance")
            ]);

        return View(model);
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
