using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 3 (Hafta 3): Aile ve Sosyal Yaşam
/// </summary>
[Authorize]
public class SocialController : Controller
{
    public IActionResult Index()
    {
        ViewData["ActiveTab"] = "Social";
        return View();
    }
}
