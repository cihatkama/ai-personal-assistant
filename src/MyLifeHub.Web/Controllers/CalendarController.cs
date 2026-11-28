using Microsoft.AspNetCore.Mvc;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 4 (Hafta 4): Takvim ve Aktivite Planlama
/// </summary>
public class CalendarController : Controller
{
    public IActionResult Index()
    {
        ViewData["ActiveTab"] = "Calendar";
        return View();
    }
}
