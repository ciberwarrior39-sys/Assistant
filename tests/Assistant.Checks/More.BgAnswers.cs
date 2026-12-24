using System.Text.RegularExpressions;
using Assistant.Core;
using Assistant.Core.Agenda;
using Assistant.Core.Mail;
using Assistant.Core.Notifications;
using Assistant.Core.Search;
using Assistant.Core.Understanding;

namespace Assistant.Checks;

static partial class More
{
    static partial void BgAnswers(CheckFn check, string root, string cases)
    {
        DateTime now = new(2026, 12, 22, 12, 0, 0);
        Directory.CreateDirectory(Path.Combine(root, "docs"));
        File.WriteAllText(Path.Combine(root, "docs", "a.txt"), "x");
        List<FileHit> hits = [new(Path.Combine(root, "docs"), now)];
        Notice[] notices = [new("Viber", "Мама", "Ела", now), new("Viber", "Мама", "Ела", now.AddDays(-2))];

        string[] Say() =>
        [
            CalendarAnswers.AnswerAsync(CalendarAnswers.ForButton("tomorrow", now), new BgCalendar(now), now, CancellationToken.None).Result,
            CalendarAnswers.AnswerAsync(CalendarAnswers.ForButton("next", now), new BgCalendar(now), now, CancellationToken.None).Result,
            MailAnswers.AnswerAsync(new MailAsk("", true), new BgMail(now), now, CancellationToken.None).Result,
            NotificationAnswers.Answer(notices, "", null, now),
            FileDescriber.DescribeList(hits, plainAsked: true).Replace(root, ""),
            ScamSigns.Check("Спешно: плати митническа такса на dhl-paket.top").Describe() + "\n" + ScamSigns.Advice,
        ];

        var tool = new Assistant.Core.Tools.SearchFilesTool(new BgSearch(now));
        string Found(string word) => tool.ExecuteAsync(System.Text.Json.JsonDocument.Parse($"{{\"keywords\":[\"{word}\"],\"kind\":\"file\"}}").RootElement, CancellationToken.None).Result.Reply!;
        check("english search reply stays", Found("two") == "I found 2 files, newest first.", Found("two"));

        string[] english = Say();
        string[] bulgarian;
        ScamReport report;
        try
        {
            ReplyLanguage.Bulgarian = true;
            bulgarian = Say();
            check("bg search reply", Found("two") == "Намерих 2 файла, най-новите са най-отгоре.", Found("two"));
            check("bg nothing found", Found("nothing") == "Не намерих файл с „nothing“ в името. Пробвай с друга дума от него.", Found("nothing"));
            report = ScamSigns.Check("Send your password to http://bit.ly/x");
        }
        finally
        {
            ReplyLanguage.Bulgarian = false;
        }

        // No two English words in a row; names (Viber, DHL, hosts) stand alone.
        foreach (string answer in bulgarian)
            check("bg answer holds no English sentence", !Regex.IsMatch(answer, @"(?<![\p{L}.-])[a-z]{2,} [a-z]{2,}(?![\p{L}.-])", RegexOptions.IgnoreCase), answer);
        check("bg calendar", bulgarian[0].StartsWith("В календара ти за утре:") && bulgarian[1].StartsWith("Следва: Обяд, утре в 13:00"), bulgarian[0] + bulgarian[1]);
        check("bg mail counts", bulgarian[2].StartsWith("2 непрочетени имейла."), bulgarian[2]);
        check("bg notifications", bulgarian[3].StartsWith("2 известия:") && bulgarian[3].Contains("20 декември"), bulgarian[3]);
        check("bg file description", bulgarian[4].Contains("обикновена папка с 1 файл"), bulgarian[4]);
        check("english stays", english[0].StartsWith("On your calendar for tomorrow:") && english[2].StartsWith("2 unread emails.")
              && english[3].StartsWith("2 notifications:") && english[4].Contains("a plain folder with 1 file, like a.txt"), string.Join(" | ", english));
        check("the model gets the scam signs in English", report.Signs.Count > 0 && report.ForModel().Contains("It asks for a password") && !report.Signs[0].StartsWith("It "), report.ForModel());
    }

    sealed class BgCalendar(DateTime now) : ICalendarSource
    {
        public bool Connected => true;
        public Task<IReadOnlyList<CalendarEvent>> BetweenAsync(DateTime from, DateTime to, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<CalendarEvent>>([new CalendarEvent("Обяд", now.Date.AddDays(1).AddHours(13), now.Date.AddDays(1).AddHours(14), false)]);
    }

    sealed class BgSearch(DateTime now) : IFileSearch
    {
        public string Name => "fake";
        public bool IsAvailable(out string problem)
        {
            problem = "";
            return true;
        }
        public Task<FileSearchResult> SearchAsync(FileSearchQuery query, CancellationToken ct) => Task.FromResult(new FileSearchResult(true,
            query.Keywords.Contains("two") ? [new FileHit("two.txt", now), new FileHit("two.pdf", now)] : []));
    }

    sealed class BgMail(DateTime now) : IMailbox
    {
        public IReadOnlyList<string> Accounts => ["лична"];
        MailFound Two => new([new MailLine("Иван", "", now), new MailLine("Мария", "Здравей", now.AddDays(-5))], 2);
        public Task<MailFound> UnreadAsync(string account, CancellationToken ct) => Task.FromResult(Two);
        public Task<MailFound> FromAsync(string name, int days, string account, CancellationToken ct) => Task.FromResult(Two);
        public Task<MailFound> LatestAsync(string name, string account, CancellationToken ct) => Task.FromResult(Two);
    }
}
