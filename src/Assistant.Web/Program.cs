using System.Text.Encodings.Web;
using System.Text.Unicode;
using Assistant.Web;

// Everything is found next to the program, so it runs the same from any folder.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.WebHost.UseStaticWebAssets();
builder.Services.AddControllersWithViews();
// Bulgarian stays readable in the saved pages instead of becoming &#x41F; codes.
builder.Services.AddSingleton(HtmlEncoder.Create(UnicodeRanges.All));

string? exportTo = builder.Configuration["export"];
if (exportTo is not null)
{
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Logging.SetMinimumLevel(LogLevel.Warning);
}

var app = builder.Build();
app.UseStatusCodePagesWithReExecute("/404");
app.UseStaticFiles();
app.MapControllers();

if (exportTo is null)
{
    app.Run();
    return 0;
}

await app.StartAsync();
int problems = await Export.SaveAsync(app.Urls.First(), exportTo, Site.Address);
await app.StopAsync();
return problems == 0 ? 0 : 1;
