using Assistant.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Assistant.Web.Controllers;

public sealed class HomeController : Controller
{
    /// <summary>The bare address: sends the visitor to their language.</summary>
    [HttpGet("/")]
    public IActionResult Start() => View();

    [HttpGet("/{lang:regex(^(en|bg)$)}")]
    public IActionResult Index() => View(HelpTopics.All);

    /// <summary>Saved as 404.html, and shown for a wrong address while the site runs.</summary>
    [HttpGet("/404")]
    public IActionResult Missing()
    {
        Response.StatusCode = 404;
        return View();
    }
}
