using Microsoft.AspNetCore.Mvc;

namespace Assistant.Web.Controllers;

public sealed class AboutController : Controller
{
    [HttpGet("/{lang:regex(^(en|bg)$)}/features")]
    public IActionResult Features() => View();

    [HttpGet("/{lang:regex(^(en|bg)$)}/download")]
    public IActionResult Download() => View();
}
