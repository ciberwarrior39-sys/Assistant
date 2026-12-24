using Assistant.Core.Trouble;
using Assistant.Web.Models;
using Microsoft.AspNetCore.Mvc;

namespace Assistant.Web.Controllers;

[Route("/{lang:regex(^(en|bg)$)}/help")]
public sealed class HelpController : Controller
{
    [HttpGet("")]
    public IActionResult Index() => View();

    [HttpGet("{slug}")]
    public IActionResult Topic(string slug) => HelpTopics.Find(slug) is { } topic ? View(topic) : NotFound();

    // Only the listed spelling has a page: Find would also answer 0x80070652 with 1618's.
    [HttpGet("error/{code}")]
    public IActionResult Error(string code) =>
        ErrorCodes.All.FirstOrDefault(advice => advice.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) is { } found ? View(found) : NotFound();

    [HttpGet("blue-screen/{code}")]
    public IActionResult BlueScreen(string code) =>
        StopCodes.All.FirstOrDefault(stop => $"0x{stop.Code:X}".Equals(code, StringComparison.OrdinalIgnoreCase)) is { } found ? View(found) : NotFound();
}
