using Assistant.Core.Trouble;

namespace Assistant.Checks;

/// <summary>Error and blue-screen codes: lookups in any spelling, the installer and Windows pairs, unknown codes and the wording rules.</summary>
static partial class More
{
    static partial void Codes(CheckFn check, string root, string cases)
    {
        string[] errorCodes =
        [
            "0x80070002", "0x80070003", "0x80070005", "0x80070020", "0x80070422", "0x80070490", "0x8007000D",
            "0x80072EE2", "0x80072EFD", "0x80072EFE", "0x80072F8F", "0x80240034", "0x80240022", "0x8024001E",
            "0x8024002E", "0x8024402C", "0x80244022", "0x80246007", "0x80248007", "0x800F081F", "0x800F0922",
            "0x800F0831", "0x80242016", "0xC1900101", "0xC1900208",
            "1601", "1602", "1603", "1605", "1612", "1618", "1619", "1625", "1638", "1641", "3010",
            "0xC0000005", "0xC0000142", "0xC000007B", "0xC0000135",
        ];
        int[] installers = [1601, 1602, 1603, 1605, 1612, 1618, 1619, 1625, 1638, 1641, 3010];
        uint[] stopCodes =
        [
            0x0A, 0x19, 0x1A, 0x1E, 0x24, 0x3B, 0x50, 0x74, 0x7A, 0x7B, 0x7E, 0x7F, 0x80, 0x9C, 0x9F, 0xBE, 0xC2,
            0xC4, 0xC5, 0xD1, 0xEF, 0xF4, 0xF7, 0xFC, 0x101, 0x109, 0x116, 0x124, 0x133, 0x139, 0x13A, 0x154, 0x1CA,
            0xC000021A,
        ];

        // Every spelling of a code finds the same advice.
        ErrorAdvice? plain = ErrorCodes.Find("0x80070005");
        foreach (string spelling in new[] { "0x80070005 ", "  0x80070005", "0X80070005", "0x80070005\t", " 0X80070005 " })
            check($"error code spelling \"{spelling}\"", plain is not null && Equals(ErrorCodes.Find(spelling), plain), "not the same advice");
        check("error code lower-case digits", Equals(ErrorCodes.Find("0x8007000d"), ErrorCodes.Find("0x8007000D")) && ErrorCodes.Find("0x8007000d") is not null);
        check("installer number with spaces", Equals(ErrorCodes.Find(" 1603 "), ErrorCodes.Find("1603")) && ErrorCodes.Find(" 1603 ") is not null);
        check("installer number with leading zeros", Equals(ErrorCodes.Find("01603"), ErrorCodes.Find("1603")));

        // The Windows form of an installer number (0x8007 + the number) is the same error.
        foreach (int number in installers.Where(number => number != 1603)) // 1603 as 0x80070643 is mostly about updates
        {
            ErrorAdvice? asNumber = ErrorCodes.Find(number.ToString());
            ErrorAdvice? asWindows = ErrorCodes.Find("0x8007" + number.ToString("X4"));
            check($"installer {number} and 0x8007{number:X4} are the same advice", asNumber is not null && Equals(asNumber, asWindows), $"got {asWindows?.Code ?? "nothing"}");
        }
        check("0x80070643 is about Windows' updates first", ErrorCodes.Find("0x80070643")?.Code == "0x80070643");
        check("0x80070BC2 is installer 3010", ErrorCodes.Find("0x80070BC2")?.Code == "3010");

        // Installer outcomes a person needs to read correctly.
        check("1602 says the user cancelled", ErrorCodes.Find("1602")?.Meaning.Contains("cancel", StringComparison.OrdinalIgnoreCase) == true);
        check("1641 says the install worked", ErrorCodes.Find("1641")?.Meaning.Contains("worked") == true);
        check("3010 says the install worked and a restart is needed", ErrorCodes.Find("3010")?.Meaning.Contains("worked") == true && ErrorCodes.Find("3010")?.Step.Contains("Restart") == true);

        // Unknown or unverified codes stay unknown: null, never a guess.
        foreach (string unknown in new[] { "0x12345678", "0x80070006", "0x8024402D", "1234", "1600", "0x8007", "0x", "", "   ", "abc", "1603a", "0x8024402C0" })
            check($"unknown error code \"{unknown}\" gives nothing", ErrorCodes.Find(unknown) is null);
        check("0x1000007E is 0x7E", StopCodes.Find(0x1000007E)?.Code == 0x7E);
        check("a typed blue screen code is explained", UpdateReport.Explain("0x00000124", false)?.Text.Contains("WHEA") == true);

        // Every entry has all four texts, and the right language in each.
        foreach (string code in errorCodes)
        {
            ErrorAdvice? advice = ErrorCodes.Find(code);
            check($"error {code} is known", advice is not null);
            if (advice is null) continue;
            check($"error {code} is its own entry", advice.Code == code, $"got {advice.Code}");
            CheckTexts($"error {code}", advice.Meaning, advice.MeaningBg, advice.Step, advice.StepBg);
        }
        foreach (uint code in stopCodes)
        {
            StopCode? stop = StopCodes.Find(code);
            check($"stop code 0x{code:X} is known", stop is not null && stop.Code == code && stop.Name.Length > 0);
            if (stop is null) continue;
            CheckTexts($"stop code 0x{code:X}", stop.Meaning, stop.MeaningBg, stop.Step, stop.StepBg);
        }

        // Codes that aren't checked are left out, and guessing none of them.
        foreach (uint unknown in new uint[] { 0x0, 0x1234, 0x119, 0xA0, 0x153, 0xC0000001 })
            check($"stop code 0x{unknown:X} gives nothing", StopCodes.Find(unknown) is null);

        // Advice that must never be given.
        foreach (string code in errorCodes)
        {
            ErrorAdvice? advice = ErrorCodes.Find(code);
            if (advice is null) continue;
            check($"error {code} advice is safe", Safe(advice.Step, advice.StepBg), $"got {advice.Step}");
        }
        foreach (uint code in stopCodes)
        {
            StopCode? stop = StopCodes.Find(code);
            if (stop is null) continue;
            check($"stop code 0x{code:X} advice is safe", Safe(stop.Step, stop.StepBg), $"got {stop.Step}");
        }

        void CheckTexts(string name, string meaning, string meaningBg, string step, string stepBg)
        {
            string[] english = [meaning, step];
            string[] bulgarian = [meaningBg, stepBg];
            check($"{name} texts are not empty", english.Concat(bulgarian).All(text => text.Length > 0));
            check($"{name} texts are at most 260 characters", english.Concat(bulgarian).All(text => text.Length <= 260), "too long");
            check($"{name} English has no Cyrillic", english.All(text => !HasCyrillic(text)), "Cyrillic in English text");
            check($"{name} Bulgarian is mostly Cyrillic", bulgarian.All(text => CyrillicShare(text) >= 0.6), "Bulgarian text is mostly Latin");
            check($"{name} Bulgarian uses „“ quotes, not straight ones", bulgarian.All(text => !text.Contains('"')), "straight quote");
            check($"{name} meaning is one sentence", OneSentence(meaning), meaning);
        }

        static bool Safe(string step, string stepBg)
        {
            string english = step.ToLowerInvariant();
            string bulgarian = stepBg.ToLowerInvariant();
            string[] banned = ["regedit", "registry", "antivirus", "administrator", "driver updater", "repair tool", "dism", "sfc ", "run as admin", "turn off your"];
            string[] bannedBg = ["регистър", "регедит", "антивирус", "администратор", "ремонт", "драйвъръпдейтър"];
            return !banned.Any(word => english.Contains(word, StringComparison.Ordinal)) && !bannedBg.Any(word => bulgarian.Contains(word, StringComparison.Ordinal));
        }

        static bool HasCyrillic(string text) => text.Any(letter => letter is >= 'А' and <= 'я' or 'Ё' or 'ё');

        static double CyrillicShare(string text)
        {
            int letters = text.Count(char.IsLetter);
            if (letters == 0) return 0;
            int cyrillic = text.Count(letter => letter is >= 'А' and <= 'я' or 'Ё' or 'ё');
            return (double)cyrillic / letters;
        }

        static bool OneSentence(string text) => text.TrimEnd('.', '!', '?').IndexOfAny(['.', '!', '?']) < 0;
    }
}
