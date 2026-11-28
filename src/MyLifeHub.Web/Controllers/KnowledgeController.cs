using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MyLifeHub.Web.Controllers;

/// <summary>
/// Modül 5 (Hafta 5): Kişisel Bilgi Merkezi
/// </summary>
[Authorize]
public class KnowledgeController : Controller
{
    public IActionResult Index()
    {
        ViewData["ActiveTab"] = "Knowledge";
        return View();
    }
}
