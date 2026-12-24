using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using static Assistant.Core.ReplyLanguage;

namespace Assistant.Core;

/// <summary>
/// Timers and reminders the user sets by asking ("set a timer for 5 minutes", "remind me tomorrow at 9 to ...").
/// The app shows and says them when they're due, and keeps them in reminders.json so they survive a restart.
/// </summary>
public interface IReminders
{
    /// <summary>Starts a timer, counted in real time from now; false if too many are running.</summary>
    bool Start(TimeSpan after, string label);

    /// <summary>A reminder at a set time on the wall clock ("tomorrow at 9"); false if too many are waiting.</summary>
    bool At(DateTime due, string label);

    /// <summary>
    /// A reminder a length of time from now ("in 2 hours"), counted in real time, so a clock change on the way doesn't
    /// move it; false if too many are waiting.
    /// </summary>
    bool After(TimeSpan after, string label) => At(DateTime.Now + after, label);

    IReadOnlyList<(string Label, TimeSpan Left)> Running { get; }

    /// <summary>Everything waiting, soonest first, Due as the wall clock shows it.</summary>
    IReadOnlyList<(string Label, DateTime Due, bool Timer)> Upcoming { get; }

    int CancelAll();

    /// <summary>Cancels the one reminder matching the words; returns the labels that matched (one means it was cancelled).</summary>
    IReadOnlyList<string> Cancel(string words);
}

/// <summary>
/// Small requests answered by code, instantly, before any model: coin flips, dice, random numbers, picking
/// between options, the time and date, arithmetic and timers. A language model can't be random, doesn't know
/// the time and gets sums wrong, so these never reach it. Patterns are strict so ordinary chat isn't caught.
/// </summary>
public static partial class QuickAnswers
{
    const int MaxDice = 10;
    const int MaxSides = 1000;
    static readonly TimeSpan MaxTimer = TimeSpan.FromHours(24);

    public static string? TryAnswer(string message, DateTime now, Random random, IReminders? reminders)
    {
        string text = Normalize(message);
        if (text.Length == 0 || text.Length > 120) return null;

        if (Coin().IsMatch(text) || CoinBg().IsMatch(text))
            return random.Next(2) == 0 ? T("Heads!", "Ези!") : T("Tails!", "Тура!");

        if (Dice().Match(text) is { Success: true } dice) return RollDice(dice, random);
        if (DiceBg().Match(text) is { Success: true } zar) return RollDice(zar, random);
        if (Number().Match(text) is { Success: true } number) return PickNumber(number, random);
        if (NumberBg().Match(text) is { Success: true } chislo) return PickNumber(chislo, random);
        if (Choice().Match(text) is { Success: true } choice) return PickOption(choice.Groups["options"].Value, random);

        if (ChoiceBg().Match(text) is { Success: true } izbor) return PickOption(izbor.Groups["options"].Value, random);

        if (Time().IsMatch(text) || TimeBg().IsMatch(text)) return T($"It's {now:HH:mm}.", $"Часът е {now:HH:mm}.");
        if (Date().IsMatch(text) || DateBg().IsMatch(text)) return T($"Today is {now.ToString("dddd, d MMMM yyyy", CultureInfo.InvariantCulture)}.",
                                             $"Днес е {Day(now)}, {DayMonth(now)} {now.Year} година.");

        if (reminders is not null)
        {
            if (TimerStart().Match(text) is { Success: true } timer) return StartTimer(timer, reminders);
            if (TimerStartBg().Match(text) is { Success: true } taimer) return StartTimer(taimer, reminders);
            if (TimerCancel().IsMatch(text) || TimerCancelBg().IsMatch(text))
            {
                int cancelled = reminders.CancelAll();
                return cancelled == 0 ? T("No timers are running.", "Няма пуснати таймери.")
                     : cancelled == 1 ? T("Timer cancelled.", "Спрях таймера.")
                     : T($"{cancelled} timers cancelled.", $"Спрях {Counted(cancelled, 'm', "таймер", "таймера")}.");
            }
            if (TimerLeft().IsMatch(text) || TimerLeftBg().IsMatch(text)) return TimeLeft(reminders);
        }

        if (Percent().Match(text) is { Success: true } percent) return PercentOf(percent);
        if (PercentBg().Match(text) is { Success: true } procent) return PercentOf(procent);
        return Arithmetic(text);
    }

    // "Hey, can you please flip a coin?" -> "flip a coin"
    static string Normalize(string message)
    {
        string text = message.Trim().ToLowerInvariant().Replace('’', '\'');
        text = Lead().Replace(text, "");
        return text.TrimEnd('?', '!', '.', ' ');
    }

    static string RollDice(Match match, Random random)
    {
        int count = ParseCount(match.Groups["count"].Value);
        // TryParse: "d99999999999" would overflow; it's then just too many sides.
        int sides = !match.Groups["sides"].Success ? 6
                  : int.TryParse(match.Groups["sides"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : int.MaxValue;
        if (count < 1 || count > MaxDice) return T($"I can roll 1 to {MaxDice} dice at a time.", $"Мога да хвърля от 1 до {MaxDice} зара наведнъж.");
        if (sides < 2 || sides > MaxSides) return T($"Dice need 2 to {MaxSides} sides.", $"Заровете трябва да имат между 2 и {MaxSides} страни.");

        int[] rolls = Enumerable.Range(0, count).Select(_ => random.Next(1, sides + 1)).ToArray();
        if (count == 1) return T($"You rolled {rolls[0]}.", $"Падна се {rolls[0]}.");
        string all = JoinAnd(rolls.Select(roll => roll.ToString(CultureInfo.InvariantCulture)));
        return T($"You rolled {all} (total {rolls.Sum()}).", $"Паднаха се {all} (общо {rolls.Sum()}).");
    }

    static string PickNumber(Match match, Random random)
    {
        if (!match.Groups["low"].Success) return $"{random.Next(1, 101)}.";
        if (!long.TryParse(match.Groups["low"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long low)
            || !long.TryParse(match.Groups["high"].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long high)
            || low == long.MaxValue || high == long.MaxValue) // high + 1 below would overflow
            return T("Those numbers are too big for me.", "Тези числа са ми твърде големи.");
        if (low > high) (low, high) = (high, low);
        return $"{random.NextInt64(low, high + 1)}.";
    }

    static string? PickOption(string options, Random random)
    {
        string[] choices = OptionSplit().Split(options)
            .Select(option => option.Trim(' ', ',', '"', '\''))
            .Where(option => option.Length > 0)
            .Distinct()
            .ToArray();
        if (choices.Length < 2) return null;
        string picked = choices[random.Next(choices.Length)];
        return T($"I pick {picked}.", $"Избирам {picked}.");
    }

    static string StartTimer(Match match, IReminders reminders)
    {
        // A huge amount would overflow TimeSpan; anything over 100,000 is past 24 hours in every unit anyway.
        if (!double.TryParse(Amount(match.Groups["amount"].Value), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double amount)
            || amount > 100_000)
            return TimerRange;
        string unit = match.Groups["unit"].Value;
        TimeSpan after = unit[0] switch
        {
            's' or 'с' => TimeSpan.FromSeconds(amount),
            'h' or 'ч' => TimeSpan.FromHours(amount),
            _ => TimeSpan.FromMinutes(amount),
        };
        if (after < TimeSpan.FromSeconds(1) || after > MaxTimer) return TimerRange;

        string label = match.Groups["label"].Success ? match.Groups["label"].Value.Trim() : "";
        if (!reminders.Start(after, label)) return T("That's a lot of timers already. Cancel some first.", "Вече има твърде много таймери. Първо спри някой.");

        string length = Describe(after);
        return label.Length > 0
            ? T($"OK, I'll remind you to {label} in {length}.", $"Добре, ще ти напомня след {length}: {label}.")
            : T($"Timer set for {length}.", $"Пуснах таймер за {length}.");
    }

    static string TimeLeft(IReminders reminders)
    {
        var running = reminders.Running;
        if (running.Count == 0) return T("No timers are running.", "Няма пуснати таймери.");
        return string.Join(" ", running.Select(timer =>
            (timer.Label.Length > 0 ? T($"\"{timer.Label}\": ", $"„{timer.Label}“: ") : T("Timer: ", "Таймер: "))
            + T($"{Describe(timer.Left)} left.", $"още {Describe(timer.Left)}.")));
    }

    static string? PercentOf(Match match)
    {
        if (!double.TryParse(match.Groups["percent"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double percent)
            || !double.TryParse(match.Groups["of"].Value.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double of))
            return null; // digits from another script (\d matches those too)
        return T($"{Format(percent)}% of {Format(of)} is {Format(percent / 100 * of)}.",
                 $"{Format(percent)}% от {Format(of)} е {Format(percent / 100 * of)}.");
    }

    // "what's 12 times 7" -> "12 × 7 = 84". Only digits, brackets and + - * / ever reach the evaluator.
    static string? Arithmetic(string text)
    {
        string expression = MathLead().Replace(text, "");
        expression = expression
            .Replace("multiplied by", "*").Replace("times", "*").Replace(" x ", " * ").Replace("×", "*")
            .Replace("divided by", "/").Replace("over", "/").Replace("÷", "/")
            .Replace("plus", "+").Replace("minus", "-")
            .Replace("умножено по", "*").Replace("разделено на", "/").Replace("делено на", "/").Replace(" по ", " * ").Replace("плюс", "+").Replace("минус", "-");
        // "1,000" groups thousands; any other comma between digits is a decimal one ("2,5" is 2.5, as written in Bulgaria).
        expression = DecimalComma().Replace(ThousandsComma().Replace(expression, ""), ".").Replace(",", "");
        if (!MathOnly().IsMatch(expression) || !MathOperator().IsMatch(expression)) return null;

        try
        {
            object result = new DataTable { Locale = CultureInfo.InvariantCulture }.Compute(expression, "");
            double value = Convert.ToDouble(result, CultureInfo.InvariantCulture);
            if (double.IsInfinity(value) || double.IsNaN(value)) return T("That can't be worked out (dividing by zero?).", "Това не може да се сметне (деление на нула?).");
            string shown = Spaces().Replace(expression.Replace("*", " × ").Replace("/", " ÷ ").Replace("+", " + ").Replace(" - ", " - "), " ").Trim();
            return $"{T(shown, shown.Replace('.', ','))} = {Format(value)}";
        }
        catch (DivideByZeroException)
        {
            return T("You can't divide by zero.", "Не може да се дели на нула.");
        }
        catch (Exception ex) when (ex is EvaluateException or SyntaxErrorException or OverflowException)
        {
            return null; // not a sum after all: let the model have it
        }
    }

    static int ParseCount(string word) => word switch
    {
        "" or "a" or "an" or "one" or "the" or "един" or "едно" => 1,
        "two" or "pair of" or "два" or "две" => 2,
        "three" or "три" => 3,
        "four" or "четири" => 4,
        "five" or "пет" => 5,
        _ => int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int count) ? count : int.MaxValue, // too many
    };

    // "2,5", and the small numbers people say as words.
    static string Amount(string text) => text switch
    {
        "половин" => "0.5",
        "един" or "една" => "1",
        "два" or "две" => "2",
        "три" => "3",
        "пет" => "5",
        "десет" => "10",
        _ => text.Replace(',', '.'),
    };

    static string TimerRange => T("Timers can be from 1 second to 24 hours.", "Таймерът може да е от една секунда до 24 часа.");

    static string Describe(TimeSpan span)
    {
        if (span.TotalSeconds < 60) return Seconds((int)Math.Ceiling(span.TotalSeconds));
        if (span.TotalMinutes < 60)
        {
            int seconds = span.Seconds;
            return Minutes((int)span.TotalMinutes) + (seconds > 0 ? T(" ", " и ") + Seconds(seconds) : "");
        }
        return Hours((int)span.TotalHours) + (span.Minutes > 0 ? T(" ", " и ") + Minutes(span.Minutes) : "");
    }

    internal static string Hours(int count) => T(Plural(count, "hour"), Counted(count, 'm', "час", "часа"));
    internal static string Minutes(int count) => T(Plural(count, "minute"), Counted(count, 'f', "минута", "минути"));
    static string Seconds(int count) => T(Plural(count, "second"), Counted(count, 'f', "секунда", "секунди"));

    static string Plural(int count, string unit) => count == 1 ? $"1 {unit}" : $"{count} {unit}s";

    static readonly string[] Tens = ["двайсет", "трийсет", "четирийсет", "петдесет", "шейсет", "седемдесет", "осемдесет", "деветдесет"];

    /// <summary>
    /// A Bulgarian number with its noun. The voice reads a bare 1 or 2 as neuter ("едно минута"), so numbers ending in
    /// them (not 11 and 12) are written as words in the noun's gender: 'm', 'f' or 'n'.
    /// </summary>
    internal static string Counted(int count, char gender, string one, string many)
    {
        string number = count.ToString(CultureInfo.InvariantCulture);
        if (count is > 0 and < 100 && count % 10 is 1 or 2 && count is not (11 or 12))
        {
            number = count % 10 == 1
                ? gender == 'm' ? "един" : gender == 'f' ? "една" : "едно"
                : gender == 'm' ? "два" : "две";
            if (count > 20) number = $"{Tens[count / 10 - 2]} и {number}";
        }
        return $"{number} {(count == 1 ? one : many)}";
    }

    static string Format(double value)
    {
        string text = Math.Round(value, 6).ToString("0.######", CultureInfo.InvariantCulture);
        return T(text, text.Replace('.', ','));
    }

    static string JoinAnd(IEnumerable<string> items)
    {
        var list = items.ToList();
        return list.Count == 1 ? list[0] : string.Join(", ", list[..^1]) + T(" and ", " и ") + list[^1];
    }

    // ---- The same in Bulgarian ----

    [GeneratedRegex(@"^(хвърли|хвърлиш|метни)( ми)?( една)? монета$|^ези (или )?тура$")]
    private static partial Regex CoinBg();

    [GeneratedRegex(@"^(?:хвърли|хвърлиш|метни)(?: ми)?(?: (?<count>един|едно|два|две|три|четири|пет|\d+))? (?:зар|зарче|зара|зарове|заровете|зарчета)$")]
    private static partial Regex DiceBg();

    [GeneratedRegex(@"^(?:кажи|избери|дай|намисли)(?: ми)?(?: едно)?(?: случайно| произволно)? число(?: (?:между|от) (?<low>-?\d+) (?:и|до) (?<high>-?\d+))?$")]
    private static partial Regex NumberBg();

    [GeneratedRegex(@"^(?:избери|реши)(?: ми| вместо мен)?(?: едно)?:? (?<options>.+ или .+)$")]
    private static partial Regex ChoiceBg();

    [GeneratedRegex(@"^(?:кажи ми )?(?:колко е (?:часът|часа)(?: сега)?|колко часът е(?: сега)?|кое време е|часът)$")]
    private static partial Regex TimeBg();

    [GeneratedRegex(@"^(?:кажи ми )?(?:(?:кой|какъв) ден (?:сме|е)(?: днес)?|(?:коя|каква) дата (?:сме|е)(?: днес)?|кое число сме(?: днес)?|днешната дата|дата)$")]
    private static partial Regex DateBg();

    [GeneratedRegex(@"^(?:(?:пусни|пуснеш|сложи|сложиш|настрой|настроиш|направи|включи|стартирай)(?: ми)?(?: един)? )?таймер(?: за| на)? (?<amount>\d+(?:[.,]\d+)?|половин|един|една|два|две|три|пет|десет) ?(?<unit>секунди|секунда|сек|с|минути|минута|мин|м|часа|час|ч)$")]
    private static partial Regex TimerStartBg();

    [GeneratedRegex(@"^(?:спри|изключи|махни|отмени|изтрий)(?: ми)?(?: всички)? (?:таймер|таймера|таймерите|таймери)$")]
    private static partial Regex TimerCancelBg();

    [GeneratedRegex(@"^(?:колко (?:време )?(?:остава|още)(?: на таймера| до края)?|таймер|таймера|таймери)$")]
    private static partial Regex TimerLeftBg();

    [GeneratedRegex(@"^(?:колко (?:е|са|прави) )?(?<percent>\d+(?:[.,]\d+)?) ?(?:%|процента|процент) от (?<of>\d+(?:[.,]\d+)?)$")]
    private static partial Regex PercentBg();

    [GeneratedRegex(@"^((hey|hi|ok|okay|хей|ей|добре)[, ]+)?((can|could|would) you |will you |please |let's |lets |моля( те)?,? |можеш ли да |би ли )*")]
    private static partial Regex Lead();

    [GeneratedRegex(@"^(flip|toss)( me)? a coin$|^(flip|toss)( a)? coin$|^coin (flip|toss)$|^heads or tails$|^tails or heads$")]
    private static partial Regex Coin();

    [GeneratedRegex(@"^roll(?: me)?(?: (?<count>a|an|one|the|two|three|four|five|pair of|\d+))? ?(?:(?:dice|die)|d(?<sides>\d+)|(?:(?:dice|die) with (?<sides>\d+) sides)|(?<sides>\d+)[- ]sided (?:dice|die))$")]
    private static partial Regex Dice();

    [GeneratedRegex(@"^(pick|choose|give me|generate|say)( me)? a (random )?number( between (?<low>-?\d+) and (?<high>-?\d+)| from (?<low>-?\d+) to (?<high>-?\d+))?$|^random number( between (?<low>-?\d+) and (?<high>-?\d+)| from (?<low>-?\d+) to (?<high>-?\d+))?$")]
    private static partial Regex Number();

    [GeneratedRegex(@"^(pick|choose|decide)( one)?( for me)?( between)?:? (?<options>.+ or .+)$")]
    private static partial Regex Choice();

    [GeneratedRegex(@"\s*,\s*(?:or|или)\s+|\s+(?:or|или)\s+|\s*,\s*")]
    private static partial Regex OptionSplit();

    [GeneratedRegex(@"^(what('s| is) the time( now)?|what time is it( now)?|tell me the time|time)$")]
    private static partial Regex Time();

    [GeneratedRegex(@"^(what('s| is) (today's date|the date( today)?|today)|what day is (it|today)( today)?|what's the day today|today's date|date)$")]
    private static partial Regex Date();

    [GeneratedRegex(@"^(set (a |an |the |my )?timer|start (a |an |the |my )?timer|timer|remind me)( for| in)? (?<amount>\d+(\.\d+)?) ?(?<unit>seconds?|secs?|s|minutes?|mins?|m|hours?|hrs?|h)( to (?<label>.{1,60}))?$")]
    private static partial Regex TimerStart();

    [GeneratedRegex(@"^(cancel|stop|clear|delete)( the| my| all| all the| all my)? (timers?|reminders?)$")]
    private static partial Regex TimerCancel();

    [GeneratedRegex(@"^(how (long|much time)( is)? left( on (the|my) timers?)?|how much longer|time left|timers?)$")]
    private static partial Regex TimerLeft();

    [GeneratedRegex(@"^(what('s| is) |calculate )?(?<percent>\d+(\.\d+)?) ?(%|percent) of (?<of>\d+(\.\d+)?)$")]
    private static partial Regex Percent();

    [GeneratedRegex(@"^(what('s| is)|calculate|compute|how much is|колко (е|прави|са)|сметни|изчисли)\s+")]
    private static partial Regex MathLead();

    [GeneratedRegex(@"(?<=[0-9]),(?=[0-9]{3}(?![0-9]))")]
    private static partial Regex ThousandsComma();

    [GeneratedRegex(@"(?<=[0-9]),(?=[0-9])")]
    private static partial Regex DecimalComma();

    [GeneratedRegex(@"^[\d\s\.\+\-\*/\(\)]+$")]
    private static partial Regex MathOnly();

    [GeneratedRegex(@"\d\s*[\+\-\*/]\s*[\d\(]|\)\s*[\+\-\*/]")]
    private static partial Regex MathOperator();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
