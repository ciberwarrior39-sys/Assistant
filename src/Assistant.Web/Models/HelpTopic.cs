namespace Assistant.Web.Models;

/// <summary>Something to try. Settings: the Windows settings page that does it (an ms-settings: link), if there is one.</summary>
public sealed record HelpStep(Text What, string? Settings = null);

/// <summary>An everyday problem: a button on the home page and a page of its own.</summary>
/// <param name="Slug">Its address: /en/help/slug/.</param>
/// <param name="Button">What the button says, the same words as in the app.</param>
/// <param name="Title">The question a person would type into a search engine.</param>
/// <param name="Short">The blob's answer on the home page: the usual cause, in one or two sentences.</param>
/// <param name="Steps">What to try by hand, the likeliest fix first.</param>
/// <param name="InTheApp">What the app checks or does about it.</param>
/// <param name="Related">The slugs of problems worth a look next.</param>
public sealed record HelpTopic(string Slug, Text Button, Text Title, Text Short, HelpStep[] Steps, Text InTheApp, string[] Related);
