using System.Text.RegularExpressions;
using Assistant.Core.Actions;

namespace Assistant.Core.Trouble;

/// <summary>
/// Reads "something's wrong", "Word isn't responding", "no sound", "I can't delete report.docx" and the like, in English
/// and Bulgarian. The whole message has to say it, so "no sound in space" or "I can't move my arm" stays ordinary chat.
/// Names it can't check here ("the ship is stuck") are passed on by the runner when no such app is open.
/// </summary>
public static class TroubleRequests
{
    const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    const string Pc = @"(?:pc|computer|laptop|machine)";
    const string OnPc = $@"(?:\s+(?:on|from|in|with)\s+(?:my\s+|the\s+|this\s+)?{Pc})?";
    // Where people miss the sound or aren't heard.
    const string InApp = @"(?:\s+(?:in|on|with|в|във|по|на)\s+(?:my\s+|the\s+)?(?:youtube|ютуб|discord|дискорд|zoom|зуум|teams|тиймс|skype|скайп|viber|вайбър|whatsapp|messenger|месинджър|spotify|netflix|chrome|хром|games?|calls?|meetings?|videos?|играта|игрите|разговора|разговорите|клиповете|браузъра|браузър))?";
    const string Broken = @"(?:(?:is\s+not|isn['’]?t|are\s+not|aren['’]?t|not)\s+working|(?:does\s+not|doesn['’]?t|do\s+not|don['’]?t|won['’]?t)\s+work|(?:has\s+)?stopped\s+working|(?:is|are)\s+(?:broken|dead|not\s+detected))(?:\s+(?:anymore|any\s+more|properly|right))?";
    const string PcBg = @"(?:компютър|лаптоп)(?:а|ът|ят)?|пц(?:-то)?";
    const string BrokenBg = @"(?:не\s+(?:работи|работят|тръгва|тръгват|бачка)|спря(?:ха)?(?:\s+да\s+работи|\s+да\s+работят)?|се\s+развали(?:ха)?)";

    // Windows itself, besides the PC, when it's about crashing and restarting.
    const string Whole = $@"(?:(?:my|the|this)\s+(?:{Pc}|system)|windows)";
    const string WholeBg = $@"(?:{PcBg}|windows|уиндоус|система(?:та)?)";

    // "an app", "the program", "a window": no name given.
    static readonly Regex AnyApp = new(@"^(?:(?:an?|the|my|this|some|one)\s+)?(?:app|application|program|window|game|something|everything)$|^(?:едно?\s+|една\s+)?(?:приложение(?:то)?|програма(?:та)?|прозорец(?:а|ът)?|игра(?:та)?|нещо|всичко)$", Options);

    static readonly Regex ThePc = new($@"^(?:(?:my|the|this)\s+)?{Pc}$|^(?:{PcBg})(?:\s+ми)?$", Options);

    // The names people write in Cyrillic.
    static readonly Dictionary<string, string> InCyrillic = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ворд"] = "Word", ["уърд"] = "Word", ["ексел"] = "Excel", ["пауърпойнт"] = "PowerPoint", ["аутлук"] = "Outlook", ["хром"] = "Chrome",
        ["файърфокс"] = "Firefox", ["дискорд"] = "Discord", ["вайбър"] = "Viber", ["спотифай"] = "Spotify", ["зуум"] = "Zoom", ["скайп"] = "Skype",
        ["тиймс"] = "Teams", ["стийм"] = "Steam", ["фотошоп"] = "Photoshop",
    };

    // Never an app: people ("kill me", "I'm stuck"), and "it", which in a chat can be anything.
    static readonly Regex NotAnApp = new(@"^(?:i|i['’]m|im|we|we['’]re|you|he|she|they|people|life|phone|iphone|android|tv|code|script|store|shop|market|site|website|server|телефон(?:а|ът|ите)?|телевизор(?:а|ът)?|код(?:а|ът)?|сайт(?:а|ът)?|магазин(?:а|ът)?|it|me|myself|us|him|her|them|yourself|аз|ние|ти|той|тя|те|то|го|се|мен|себе\s+си)$", Options);

    static readonly Regex[] Menu =
    [
        new($@"^(?:help\s*[,!.]?\s+)?(?:there(?:['’]?s|\s+is)\s+something\s+wrong|(?:something|sth)(?:(?:['’]?s|\s+is|\s+went)\s+(?:wrong|broken|not\s+right|not\s+working)|\s+isn['’]?t\s+(?:right|working)))(?:\s+(?:with|on)\s+(?:my|the|this)\s+{Pc})?$", Options),
        new($@"^(?:there(?:['’]?s|\s+is)\s+|i\s+have\s+|i['’]ve\s+got\s+)?(?:a\s+)?(?:problem|trouble|issue)s?\s+with\s+(?:my|the|this)\s+{Pc}$", Options),
        new($@"^(?:what(?:['’]?s|\s+is)\s+wrong\s+with|(?:help\s+me\s+)?(?:fix|repair|troubleshoot))\s+(?:my|the|this)\s+{Pc}$", Options),
        new($@"^(?:my|the|this)\s+{Pc}\s+(?:{Broken}|is\s+acting\s+(?:up|weird|strange(?:ly)?))$", Options),
        new($@"^(?:помощ\s*[,!.]?\s+)?нещо\s+не\s+(?:е\s+наред|работи)(?:\s+(?:с|на)\s+(?:{PcBg})(?:\s+ми)?)?$", Options),
        new($@"^(?:имам|има)\s+(?:някакъв\s+)?проблем\s+(?:с|в)\s+(?:{PcBg})(?:\s+ми)?$", Options),
        new($@"^какво\s+(?:му\s+е|(?:му\s+)?(?:има|става))\s+(?:на\s+|с(?:ъс)?\s+)?(?:{PcBg})(?:\s+ми)?$", Options),
        new($@"^(?:{PcBg})(?:\s+ми)?\s+(?:{BrokenBg}|прави\s+(?:номера|проблеми))(?:\s+(?:добре|както\s+трябва))?$", Options),
        new($@"^(?:оправи|поправи)\s+(?:ми\s+)?(?:{PcBg})$", Options),
    ];

    static readonly Regex[] Restarted =
    [
        new($@"^why\s+(?:did|does|has|is)\s+{Whole}\s+(?:just\s+|suddenly\s+|keep\s+|always\s+)*(?:restart|reboot|shut\s*down|shut\s+off|turn\s+(?:itself\s+)?off|crash|die|bluescreen|blue\s+screen)(?:ed|ing|s)?(?:\s+(?:by\s+itself|on\s+its\s+own|suddenly|randomly|last\s+night|overnight|today|yesterday|again|just\s+now))*$", Options),
        new($@"^(?:my|the|this)\s+{Pc}\s+(?:just\s+|suddenly\s+|randomly\s+|always\s+)*(?:restarted|rebooted|shut\s*down|shut\s+off|turned\s+(?:itself\s+)?off|keeps\s+(?:on\s+)?(?:restarting|rebooting|shutting\s*down|shutting\s+off|turning\s+off)|restarts|shuts\s+down|turns\s+off)(?:\s+(?:by\s+itself|on\s+its\s+own|suddenly|randomly|last\s+night|overnight|again|for\s+no\s+reason))*$", Options),
        new($@"^{Whole}\s+(?:just\s+|suddenly\s+)*(?:crashed|keeps\s+(?:crashing|restarting|rebooting|shutting\s*down|turning\s+off)|crashes)(?:\s+(?:again|today|yesterday|last\s+night))?$", Options),
        new(@"^(?:(?:i|it|we)\s+(?:just\s+)?(?:got|had|gave\s+me|keep\s+getting|keep\s+having|saw)|there\s+was|why\s+(?:did|do)\s+i\s+(?:get|keep\s+getting))\s+(?:a|the|an?other)?\s*(?:blue\s*screen(?:s)?(?:\s+of\s+death)?|bsods?)(?:\s+(?:again|today|yesterday|last\s+night|just\s+now))?$|^(?:blue\s*screen|bsod)$", Options),
        new($@"^защо\s+(?:ми\s+)?(?:се\s+)?(?:ми\s+)?(?:рестартира|изключи|изключва|изгаси|изгасна|угасна|спря|срина|крашна|заби)(?:\s+(?:сам|пак|изведнъж|внезапно))?\s+{WholeBg}(?:\s+ми)?(?:\s+(?:сам|пак|изведнъж|внезапно|снощи|днес|вчера))*$", Options),
        new($@"^защо\s+{WholeBg}(?:\s+ми)?\s+(?:се\s+)?(?:рестартира|изключи|изключва|изгаси|изгасна|угасна|спря|срина|крашна)(?:\s+(?:сам|пак|изведнъж|внезапно|снощи|днес|вчера))*$", Options),
        new($@"^{WholeBg}(?:\s+ми)?\s+(?:сам\s+|изведнъж\s+|внезапно\s+|пак\s+|постоянно\s+|все\s+)*(?:се\s+)?(?:рестартира|изключи|изключва|изгасна|изгасва|угасна|угасва|срина|срива|крашна|крашва)(?:\s+(?:сам|пак|изведнъж|внезапно|снощи|днес|вчера|постоянно))*$", Options),
        new(@"^(?:(?:имах|имаше|получих|излезе(?:\s+ми)?|излиза(?:\s+ми)?|даде(?:\s+ми)?|дава(?:\s+ми)?|защо\s+(?:ми\s+)?(?:излезе|излиза|дава|даде))\s+)?син(?:ия|ият)?\s+екран(?:\s+(?:пак|днес|вчера|снощи))?$", Options),
    ];

    static readonly Regex[] Stuck =
    [
        new(@"^(?:help\s*[,!.]?\s+)?(?<x>[\p{L}\p{N}][\p{L}\p{N} .+#&'’-]{0,38}?)\s*(?:['’]s|\s+is|\s+has|\s+just|\s+keeps)*\s+(?:frozen|froze|stuck|hung|hanging|freezing|freezes|not\s+responding|isn['’]?t\s+responding|doesn['’]?t\s+respond|(?:has\s+)?stopped\s+responding|won['’]?t\s+(?:respond|close)|doesn['’]?t\s+close|not\s+closing)$", Options),
        new(@"^(?:i\s+can['’]?t|can['’]?t|cannot)\s+close\s+(?<x>.{1,40})$", Options),
        new(@"^(?:force\s*-?\s*(?:close|quit|stop)|kill)\s+(?<x>(?!the\s+process\s+of\b)[\p{L}\p{N}][\p{L}\p{N} .+#&'’-]{0,38})$", Options),
        new(@"^(?<x>[\p{L}\p{N}][\p{L}\p{N} .+#&'’-]{0,38}?)(?:\s+ми)?\s+(?:пак\s+)?(?:заби(?:ва)?|зависна|зависва|замръзна|блокира(?:л[оа]?)?|е\s+забил[оаи]?|не\s+(?:реагира|отговаря|се\s+затваря|иска\s+да\s+се\s+затвори))$", Options),
        new(@"^не\s+мога\s+да\s+затворя\s+(?<x>.{1,40})$", Options),
    ];

    static readonly Regex[] Crashed =
    [
        new(@"^why\s+(?:did|does|is|has)\s+(?<x>.{1,40}?)\s+(?:just\s+|suddenly\s+|keep\s+|always\s+)*(?:crash(?:ed|ing|es)?|clos(?:e|ed|ing)\s+(?:by\s+itself|on\s+its\s+own|suddenly))(?:\s+(?:again|today|yesterday|just\s+now))?$", Options),
        new(@"^(?<x>[\p{L}\p{N}][\p{L}\p{N} .+#&'’-]{0,38}?)\s+(?:just\s+|suddenly\s+|always\s+)*(?:crashed|crashes|(?:keeps|is|keep)\s+(?:on\s+)?crashing|(?:keeps\s+closing|closes|closed)(?:\s+(?:by\s+itself|on\s+its\s+own|suddenly))+|keeps\s+closing)(?:\s+(?:again|today|yesterday|just\s+now))?$", Options),
        new(@"^защо\s+(?:се\s+)?(?:срина|срива|крашна|крашва|затвори\s+сам[аои]?|затваря\s+сам[аои]?)\s+(?<x>.{1,40})$", Options),
        new(@"^(?:защо\s+)?(?<x>[\p{L}\p{N}][\p{L}\p{N} .+#&'’-]{0,38}?)(?:\s+ми)?\s+(?:пак\s+|постоянно\s+)?(?:се\s+срина|се\s+срива|крашна|крашва|се\s+затваря\s+сам[аои]?|се\s+затвори\s+сам[аои]?)(?:\s+(?:пак|постоянно))?$", Options),
    ];

    // "Word won't open": it often starts and closes again at once, so what Windows noted about it is the place to look.
    static readonly Regex[] WontOpen =
    [
        new(@"^(?:why\s+(?:won['’]?t|doesn['’]?t)\s+(?<x>.{1,40}?)\s+(?:open|start|launch)|(?<x>[\p{L}\p{N}][\p{L}\p{N} .+#&'’-]{0,38}?)\s+(?:won['’]?t|doesn['’]?t|does\s+not|will\s+not|isn['’]?t)\s+(?:open|start|launch)(?:ing)?)(?:\s+(?:anymore|again))?$", Options),
        new(@"^(?:защо\s+)?(?<x>[\p{L}\p{N}][\p{L}\p{N} .+#&'’-]{0,38}?)(?:\s+ми)?\s+не\s+(?:се\s+(?:отваря|стартира|пуска)|тръгва|иска\s+да\s+(?:се\s+отвори|тръгне))$", Options),
    ];

    static readonly Regex[] Sound =
    [
        new($@"^(?:help\s*[,!.]?\s+)?(?:(?:there(?:['’]?s|\s+is)|i\s+have|i['’]ve\s+got|i\s+(?:get|hear)|why\s+(?:is\s+there|do\s+i\s+have))\s+)?no\s+(?:sound|audio)(?:\s+(?:from|in|on)\s+(?:my\s+|the\s+)?(?:speakers?|headphones?|headset|earphones|earbuds))?{InApp}{OnPc}$", Options),
        new($@"^(?:why\s+(?:is|are|does|do)\s+)?(?:my\s+|the\s+)?(?:sound|audio|speakers?|headphones?|headset|earphones|earbuds)\s+{Broken}{OnPc}$", Options),
        new($@"^(?:my\s+|the\s+)?(?:sound|audio)\s+(?:is\s+|has\s+)?(?:gone|disappeared|missing)$|^i\s+(?:can['’]?t|cannot)\s+hear\s+(?:anything|any\s+sound|a\s+thing|the\s+(?:sound|audio)){OnPc}$", Options),
        new(@"^(?:няма|нямам)\s+(?:никакъв\s+)?звук(?:\s+(?:от|на|в)\s+(?:колонките|слушалките|компютъра|лаптопа))?" + InApp + @"$|^(?:звука|звукът|колонките|слушалките)(?:\s+ми)?\s+(?:" + BrokenBg + @"|изчезна|го\s+няма|не\s+се\s+чува(?:т)?)$|^(?:защо\s+)?(?:не\s+чувам\s+(?:нищо|звук)|нищо\s+не\s+(?:чувам|се\s+чува)|няма\s+звук)$", Options),
    ];

    static readonly Regex[] Microphone =
    [
        new($@"^(?:why\s+(?:is|does)\s+)?(?:my\s+|the\s+)?(?:mic|microphone)\s+{Broken}{OnPc}$|^(?:they|people|others|my\s+friends?|everyone)\s+can['’]?t\s+hear\s+me{InApp}$|^(?:nobody|no\s*-?\s*one)\s+can\s+hear\s+me{InApp}$|^(?:what|which\s+(?:app|program))(?:['’]?s|\s+is)\s+using\s+(?:my\s+|the\s+)?(?:mic|microphone)$", Options),
        new(@"^микрофон(?:а|ът)?(?:\s+ми)?\s+" + BrokenBg + @"$|^не\s+ме\s+чуват$|^(?:никой\s+)?не\s+ме\s+(?:чуват|чува)\s+(?:никой\s+)?(?:в|във|по)\s+(?:discord|дискорд|teams|zoom|зуум|viber|вайбър|skype|скайп|разговора|играта)$|^кой\s+(?:ползва|използва)\s+микрофона$", Options),
    ];

    static readonly Regex[] Camera =
    [
        new($@"^(?:why\s+(?:is|does)\s+)?(?:my\s+|the\s+)?(?:web\s*cam|(?:web\s*)?camera)\s+(?:{Broken}|is\s+(?:black|blank|off)|won['’]?t\s+(?:turn|switch)\s+on|shows?\s+(?:a\s+)?black(?:\s+screen)?){OnPc}$|^(?:they|others|my\s+friends?)\s+can['’]?t\s+see\s+me$|^(?:what|which\s+(?:app|program))(?:['’]?s|\s+is)\s+using\s+(?:my\s+|the\s+)?(?:web\s*cam|(?:web\s*)?camera)$", Options),
        new(@"^(?:уеб\s*)?камера(?:та)?(?:\s+ми)?\s+(?:" + BrokenBg + @"|е\s+черна|не\s+се\s+включва)$|^не\s+ме\s+виждат$|^кой\s+(?:ползва|използва)\s+камерата$", Options),
    ];

    static readonly Regex[] Call =
    [
        new(@"^(?:they|people|others|my\s+friends?|everyone)\s+can['’]?t\s+(?:hear\s+(?:or|and)\s+see|see\s+(?:or|and)\s+hear)\s+me$", Options),
        new(@"^не\s+ме\s+(?:чуват\s+(?:и|или|нито)\s+(?:не\s+ме\s+)?виждат|виждат\s+(?:и|или|нито)\s+(?:не\s+ме\s+)?чуват)$", Options),
    ];

    static readonly Regex[] Printer =
    [
        new($@"^(?:why\s+(?:is|does|won['’]?t|isn['’]?t|can['’]?t)\s+)?(?:my\s+|the\s+|this\s+)?printer\s+(?:{Broken}|(?:isn['’]?t|is\s+not|not|won['’]?t|will\s+not|doesn['’]?t|does\s+not|can['’]?t)?\s*print(?:ing|s)?(?:\s+anything)?|(?:is\s+|says\s+(?:it['’]?s\s+)?|shows?\s+(?:as\s+)?)?offline|is\s+stuck)$", Options),
        new($@"^(?:why\s+)?(?:i\s+)?(?:can['’]?t|cannot)\s+(?:i\s+)?print(?:\s+(?:anything|this|it|a\s+(?:document|page)|my\s+(?:document|homework)))?{OnPc}$|^nothing\s+(?:is\s+)?print(?:s|ing)$", Options),
        new(@"^(?:защо\s+)?принтер(?:а|ът|ат)?(?:\s+ми)?\s+(?:" + BrokenBg + @"|не\s+(?:печата|принтира|иска\s+да\s+(?:печата|принтира))|е\s+офлайн|е\s+забил)(?:\s+нищо)?$|^(?:защо\s+)?не\s+мога\s+да\s+(?:печатам|отпечатам|принтирам|разпечатам)(?:\s+(?:нищо|документ(?:а)?))?$|^(?:нищо\s+)?не\s+(?:печата|принтира)$", Options),
    ];

    static readonly Regex[] InUse =
    [
        new(@"^(?:why\s+(?:can['’]?t|cannot)\s+i|(?:i\s+)?(?:can['’]?t|cannot)|i['’]?m\s+(?:not\s+able|unable)\s+to|unable\s+to|(?:it\s+)?won['’]?t\s+let\s+me)\s+(?:delete|remove|move|rename|erase)\s+(?<x>.{1,80})$", Options),
        new(@"^(?:what|who|which\s+(?:app|program|process))(?:['’]?s|\s+is)\s+(?:using|locking|holding)\s+(?<x>.{1,80})$", Options),
        new(@"^(?<x>.{1,80}?)\s+(?:is\s+(?:in\s+use|being\s+used|open(?:ed)?\s+in|used\s+by|locked)(?:\s+(?:by\s+)?(?:another|some\s+other|a\s+different)\s+(?:program|app|process))?|won['’]?t\s+(?:delete|get\s+deleted)|can['’]?t\s+be\s+deleted)$", Options),
        new(@"^(?:защо\s+)?не\s+(?:мога\s+да|ми\s+дава\s+да)\s+(?:изтрия|преместя|преименувам|махна|премахна)\s+(?<x>.{1,80})$", Options),
        new(@"^(?:кой|коя\s+програма|какво)\s+(?:ползва|използва|държи|заключва)\s+(?<x>.{1,80})$", Options),
        new(@"^(?<x>.{1,80}?)\s+(?:се\s+(?:използва|ползва)(?:\s+(?:от|в)\s+(?:друга|някаква|някоя)\s+програма)?|е\s+(?:отворен|зает|заключен)[ао]?(?:\s+(?:от|в)\s+(?:друга|някаква|някоя)\s+програма)?|не\s+се\s+(?:изтрива|трие))$", Options),
    ];

    // It has to be a file: a word that says so, or a name with an ending. "I can't move my arm" is neither.
    static readonly Regex FileWord = new(@"\b(?:files?|folders?|documents?|photos?|pictures?|images?|videos?|pdfs?|spreadsheets?|presentations?|shortcuts?|zip|directory)\b|\b(?:файл|папк|документ|снимк|видео|таблиц|презентаци|пряк\s+път)\p{L}*|[\p{L}\p{N}_)\]-]\.[a-z][a-z0-9]{1,4}$", Options);
    // Up to the ending: "report.docx to D:" is about report.docx.
    static readonly Regex FileName = new(@"^.*?[\p{L}\p{N}_)\]-]\.[a-z][a-z0-9]{1,4}(?=\s|$)", Options);
    static readonly Regex Elsewhere = new(@"\b(?:from|on|in|to|off|of|because|от|в|във|на|към|със?|защото)\b", Options);
    static readonly Regex StartsElsewhere = new(@"^(?:from|on|in|to|off|of|because|от|в|във|на|към|със?|защото)\b", Options);
    static readonly Regex SiteName = new(@"\.(?:net|io|com|org|bg|eu)$|^node\.js$", Options);
    static readonly Regex OnThisPc = new(@"\s+(?:on|from|in|от|на|в|във)\s+(?:my\s+|the\s+|this\s+)?(?:desktop|downloads(?:\s+folder)?|documents(?:\s+folder)?|usb(?:\s+(?:stick|drive))?|flash\s+drive|drive|disk|pc|computer|laptop|[a-z]:?|десктопа?|работния\s+плот|флашката|диска|компютъра|лаптопа|изтегляния|документи)$", Options);
    static readonly Regex OnlyFileWord = new(@"^(?:(?:an?|the|this|that|my|some|one)\s+)?(?:file|folder|document)$|^(?:(?:един|една|този|тази|някакъв|някаква)\s+)?(?:файл(?:а|ът)?|папка(?:та)?|документ(?:а|ът)?)$", Options);
    static readonly Regex ItThis = new(@"^(?:it|this|that|this\s+one|that\s+one|го|я|това|този|тази)$", Options);
    static readonly Regex LeadingFileWord = new(@"^(?:(?:the|my|this|that|a|an)\s+)?(?:file|document)\s+(?:called\s+|named\s+)?(?=\S)|^(?:файл(?:а|ът)?|документ(?:а|ът)?)\s+(?:с\s+име\s+)?(?=\S)", Options);

    static readonly Regex[] Updates =
    [
        new(@"^(?:why\s+(?:did|does|won['’]?t|is|are|do|can['’]?t)\s+)?(?:an?\s+|the\s+|my\s+|some\s+)?(?:windows\s+)?updates?\s+(?:just\s+|keeps?\s+|always\s+|has\s+|have\s+|is\s+|are\s+)*(?:fail(?:s|ed|ing)?|not\s+installing|not\s+working|stuck|isn['’]?t\s+(?:installing|working)|aren['’]?t\s+(?:installing|working)|won['’]?t\s+(?:install|work|finish)|doesn['’]?t\s+(?:install|work)|don['’]?t\s+(?:install|work)|install)(?:\s+(?:again|to\s+install))?$", Options),
        new(@"^(?:why\s+)?(?:i\s+)?(?:can['’]?t|cannot)\s+(?:i\s+)?(?:update|upgrade)\s+(?:windows|my\s+(?:pc|computer|laptop))$|^(?:windows\s+)?update\s+(?:error|problem|trouble)s?$|^windows\s+(?:won['’]?t|doesn['’]?t|can['’]?t)\s+update$", Options),
        new(@"^(?:why\s+)?(?:i\s+)?(?:can['’]?t|cannot)\s+(?:i\s+)?install\s+(?:anything|updates?|(?:an?\s+|any\s+|new\s+|this\s+)?(?:apps?|programs?|software))$|^(?:an?|the|this)\s+(?:app|program|installation|installer|setup)\s+(?:won['’]?t\s+install|failed(?:\s+to\s+install)?|doesn['’]?t\s+install|isn['’]?t\s+installing)$", Options),
        new(@"^(?:защо\s+)?(?:актуализаци(?:я|ята|и|ите)|обновлени(?:е|ето|я|ята)|ъпдейт(?:а|ът|и|ите)?)(?:\s+на\s+(?:windows|уиндоус))?(?:\s+ми)?\s+(?:не\s+(?:се\s+)?(?:става|стават|инсталира|инсталират|работи|работят|мина|минава|минават)|се\s+провал[ияа]\p{L}*|дава(?:т)?\s+грешка|заби(?:ва)?)$", Options),
        new(@"^(?:защо\s+)?(?:не\s+мога\s+да\s+(?:обновя|актуализирам|ъпдейтна)\s+(?:windows|уиндоус|компютъра|лаптопа)|(?:windows|уиндоус)\s+не\s+(?:се\s+)?(?:обновява|актуализира|ъпдейтва)|не\s+мога\s+да\s+инсталирам\s+(?:нищо|програма|програми|приложение|приложения|актуализаци\p{L}+))$", Options),
    ];

    // "0x80070005", "what is error code 0x800f081f", "грешка 0x80070070": the code with a few words around it.
    static readonly Regex Code = new(@"(?<![\p{L}\p{N}])0x[0-9a-f]{8}(?![\p{L}\p{N}])", Options);
    static readonly Regex InstallerCode = new(@"^(?:(?:what\s+(?:is|does)|какво\s+(?:е|значи))\s+)?(?:install(?:er|ation)?\s+)?(?:error|грешка)(?:\s+(?:code|код))?\s*:?\s*(?<n>16\d\d|3010)(?:\s+mean)?$", Options);
    static readonly Regex AboutCode = new(@"\b(?:errors?|codes?|mean|fix|update|install\w*|windows|getting|got|грешк\p{L}*|код\p{L}*|значи|оправ\p{L}*)\b", Options);

    /// <param name="text">The message without its polite parts (<see cref="ActionParser.Courtesy"/>).</param>
    public static ActionIntent? Parse(string text)
    {
        if (text.Length is 0 or > 160) return null;
        bool bulgarian = IsBulgarian(text);

        if (InstallerCode.Match(text) is { Success: true } installer) return new ExplainError(installer.Groups["n"].Value, bulgarian);
        MatchCollection codes = Code.Matches(text);
        if (codes.Count == 1 && (codes[0].Length == text.Length || (text.Length <= 100 && AboutCode.IsMatch(text))))
            return new ExplainError("0x" + codes[0].Value[2..].ToUpperInvariant(), bulgarian);

        if (Any(Menu, text)) return new TroubleMenu(bulgarian);
        if (Any(Restarted, text)) return new RestartHistoryCheck(bulgarian);
        if (Any(Call, text)) return new DeviceCheckUp(DeviceKind.Call, bulgarian);
        if (Any(Sound, text)) return new DeviceCheckUp(DeviceKind.Sound, bulgarian);
        if (Any(Microphone, text)) return new DeviceCheckUp(DeviceKind.Microphone, bulgarian);
        if (Any(Camera, text)) return new DeviceCheckUp(DeviceKind.Camera, bulgarian);
        if (Any(Printer, text)) return new DeviceCheckUp(DeviceKind.Printer, bulgarian);
        if (Any(Updates, text)) return new UpdateCheckUp(bulgarian);
        if (First(InUse, text) is { } file && FileOf(file.Groups["x"].Value.Trim(), bulgarian) is { } inUse) return inUse;
        if (First(Crashed, text) is { } crashed && AppOf(crashed.Groups["x"].Value) is { } crashedApp) return new CrashHistoryCheck(crashedApp, bulgarian);
        if (First(Stuck, text) is { } stuck && AppOf(stuck.Groups["x"].Value) is { } stuckApp) return new StuckAppCheck(stuckApp, bulgarian);
        if (First(WontOpen, text) is { } closed && AppOf(closed.Groups["x"].Value) is { Length: > 0 } closedApp
            && !FileWord.IsMatch(closed.Groups["x"].Value)) return new CrashHistoryCheck(closedApp, bulgarian);
        return null;
    }

    public static bool IsBulgarian(string text) => ReplyLanguage.IsBulgarian(text);

    // The app's name; "" for "an app" or the PC itself; null when it can't be one.
    static string? AppOf(string words)
    {
        string name = words.Trim().Trim('"', '\'', '„', '“', '”');
        if (AnyApp.IsMatch(name) || ThePc.IsMatch(name)) return "";
        name = Regex.Replace(name, @"^(?:my|the|this)\s+|\s+(?:app|program|window)$|\s+ми$", "", Options);
        if (name.Length == 0 || NotAnApp.IsMatch(name)) return null;
        return InCyrillic.GetValueOrDefault(name, name);
    }

    static ActionIntent? FileOf(string words, bool bulgarian)
    {
        words = OnThisPc.Replace(words, ""); // "a file on my desktop"
        if (OnlyFileWord.IsMatch(words))
            return bulgarian
                ? new FileInUseCheck("", null, true)
                : new FileInUseCheck("");
        if (ItThis.IsMatch(words)) return new FileInUseCheck(words, null, bulgarian); // only with a file from the chat: see AssistantService.FromList
        if (!FileWord.IsMatch(words) && !FileName.IsMatch(words)) return null;
        Match named = FileName.Match(words);
        if (named.Success) words = named.Value;
        string name = LeadingFileWord.Replace(words, "").Trim('"', '\'', '„', '“', '”');
        // "The file letter to mom" says it's a file; "photos from my iPhone", "the background from a photo", "node.js" aren't on this PC.
        bool forSure = !named.Success && name.Length < words.Length && !StartsElsewhere.IsMatch(name);
        if (SiteName.IsMatch(words) || !named.Success && !forSure && Elsewhere.IsMatch(words)) return null;
        return new FileInUseCheck(name, null, bulgarian) { ForSure = forSure };
    }

    static bool Any(Regex[] patterns, string text) => First(patterns, text) is not null;

    static Match? First(Regex[] patterns, string text) => patterns.Select(pattern => pattern.Match(text)).FirstOrDefault(match => match.Success);
}
