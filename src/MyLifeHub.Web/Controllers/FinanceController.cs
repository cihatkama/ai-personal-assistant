using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 2 (Hafta 2): Finans ve Üyelik Yönetimi
/// </summary>
[Authorize]
public class FinanceController : Controller
{
    public IActionResult Index()
    {
        ViewData["ActiveTab"] = "Finance";
        return View();
    }
}
