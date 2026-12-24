using Assistant.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Assistant.Web.Controllers;

public sealed class DocsController : Controller
{
    [HttpGet("/{lang:regex(^(en|bg)$)}/whats-new")]
    public IActionResult WhatsNew() => View(SourceFiles.Changelog());

    [HttpGet("/{lang:regex(^(en|bg)$)}/privacy")]
    public IActionResult Privacy(string lang) => View("Policy", SourceFiles.Page("privacy.html", lang));

    [HttpGet("/{lang:regex(^(en|bg)$)}/code-signing")]
    public IActionResult CodeSigning(string lang) => View("Policy", SourceFiles.Page("code-signing.html", lang));
}
