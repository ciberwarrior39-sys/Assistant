using Assistant.Core.Actions;

namespace Assistant.Core.Trouble;

/// <summary>What "Something's wrong" shows: everyday problems as buttons, so nobody has to know what to type.</summary>
public static class TroubleMenuText
{
    public static ActionReply Reply(bool bulgarian) => bulgarian
        ? new ActionReply("Да видим. Какво се случи?")
        {
            Options =
            [
                new("Програма е забила", new StuckAppCheck("", true)),
                new("Компютърът е бавен", new PcCheckUp(CheckUpKind.Speed, true)),
                new("Срив или рестарт", new RestartHistoryCheck(true)),
                new("Няма интернет", new PcCheckUp(CheckUpKind.Internet, true)),
                new("Няма звук", new DeviceCheckUp(DeviceKind.Sound, true)),
                new("Не ме чуват или виждат", new DeviceCheckUp(DeviceKind.Call, true)),
                new("Не печата", new DeviceCheckUp(DeviceKind.Printer, true)),
                new("Не мога да изтрия файл", new StartTyping("Кой файл? Довърши изречението с името му и натисни Enter.", "не мога да изтрия файла ")),
                new("Актуализацията не се инсталира", new UpdateCheckUp(true)),
                new("Това измама ли е?", new StartTyping("Постави съобщението след въпроса и натисни Enter.", "това измама ли е? ")),
                new("Провери целия компютър", new PcCheckUp(CheckUpKind.Full, true)),
                new("In English", new TroubleMenu(false)),
            ],
        }
        : new ActionReply("Let's have a look. What's going on?")
        {
            Options =
            [
                new("An app is stuck", new StuckAppCheck()),
                new("The PC is slow", new PcCheckUp(CheckUpKind.Speed)),
                new("It crashed or restarted", new RestartHistoryCheck()),
                new("No internet", new PcCheckUp(CheckUpKind.Internet)),
                new("No sound", new DeviceCheckUp(DeviceKind.Sound)),
                new("Others can't hear or see me", new DeviceCheckUp(DeviceKind.Call)),
                new("Can't print", new DeviceCheckUp(DeviceKind.Printer)),
                new("Can't delete a file", new StartTyping("Which file? Finish the sentence with its name and press Enter.", "can't delete the file ")),
                new("An update failed", new UpdateCheckUp()),
                new("Is this a scam?", new StartTyping("Paste the message after the question and press Enter.", "is this a scam? ")),
                new("Check the whole PC", new PcCheckUp(CheckUpKind.Full)),
                new("На български", new TroubleMenu(true)),
            ],
        };
}
