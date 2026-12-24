using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Razor;

namespace Assistant.Web;

/// <summary>The base of every view: the page's language and links that stay in it.</summary>
public abstract class SitePage<TModel> : RazorPage<TModel>
{
    /// <summary>The page's language, from its address: /bg/... or /en/...</summary>
    public bool Bg => ViewContext.RouteData.Values["lang"] as string == "bg";
    public string Lang => Bg ? "bg" : "en";

    public string T(string en, string bg) => Bg ? bg : en;
    public string T(Text text) => text.In(Bg);

    /// <summary>The same with HTML in it. Only for texts written in the views, never for data.</summary>
    public IHtmlContent H(string en, string bg) => new HtmlString(T(en, bg));

    /// <summary>A page in the same language: Link("help/no-sound") is /en/help/no-sound/.</summary>
    public string Link(string page = "") => page.Length == 0 ? $"/{Lang}/" : $"/{Lang}/{page}/";
}
