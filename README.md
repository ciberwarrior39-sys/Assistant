# Assistant

A modern, smarter Clippy-style desktop assistant for Windows. Free, local-first, and transparent:
everything it learns lives in plain files in `Documents\Assistant\`.

**English** · [Български](#изтегляне)

## Download

### [⬇ Download for Windows](https://github.com/ciberwarrior39-sys/Assistant/releases/latest/download/DesktopAssistant-win-Setup.exe)

Always the newest version (Windows 10/11, 64-bit, about 95 MB). Or see the
[download page](https://ciberwarrior39-sys.github.io/Assistant/) or [all versions](https://github.com/ciberwarrior39-sys/Assistant/releases).
You don't need "Code > Download ZIP": that's the source code, not the app.

1. **Open** `DesktopAssistant-win-Setup.exe`. No administrator rights needed.
2. **If Windows says "Windows protected your PC":** click **More info**, then **Run anyway**. Windows shows this for new
   apps without a paid code-signing certificate; the full source code is here for anyone to check.
3. **Follow the setup wizard.** It checks your PC, downloads the right AI model and asks a few questions. Then the
   character appears in the corner of the screen, with shortcuts on the desktop and in the Start menu.

Updates install themselves. To uninstall: Windows Settings > Apps > Installed apps > Assistant.
[Privacy policy](https://ciberwarrior39-sys.github.io/Assistant/privacy.html) ·
[Code signing policy](https://ciberwarrior39-sys.github.io/Assistant/code-signing.html)

**Needs:** Windows 10 or 11 (64-bit), 8 GB of RAM or more (Lite mode for less), a few GB of free space for the AI model.
A graphics card (NVIDIA or AMD, 4 GB+) is optional and makes the local AI fast. Internet only for setup, updates and
the optional cloud chat.

## Изтегляне

### [⬇ Изтегляне за Windows](https://github.com/ciberwarrior39-sys/Assistant/releases/latest/download/DesktopAssistant-win-Setup.exe)

Винаги най-новата версия (Windows 10/11, 64-битов, около 95 MB). Или вижте
[страницата за изтегляне](https://ciberwarrior39-sys.github.io/Assistant/) или [всички версии](https://github.com/ciberwarrior39-sys/Assistant/releases).
Не ви трябва „Code > Download ZIP“: това е изходният код, не програмата.

1. **Отворете** `DesktopAssistant-win-Setup.exe`. Не са нужни администраторски права.
2. **Ако Windows покаже „Windows protected your PC“** („Windows защити вашия компютър“): натиснете **More info**
   (Повече информация), после **Run anyway** (Изпълни въпреки това). Windows показва това за нови програми без платен
   сертификат за подписване; целият изходен код е тук и всеки може да го провери.
3. **Следвайте съветника за настройка.** Той проверява компютъра, изтегля подходящия модел и задава няколко въпроса.
   После човечето се появява в ъгъла на екрана, с преки пътища на работния плот и в менюто „Старт“.

Обновленията се инсталират сами. Деинсталиране: Настройки на Windows > Приложения > Инсталирани приложения > Assistant.
[Политика за поверителност](https://ciberwarrior39-sys.github.io/Assistant/privacy.html) ·
[Политика за подписване на кода](https://ciberwarrior39-sys.github.io/Assistant/code-signing.html)

**Изисквания:** Windows 10 или 11 (64-битов), 8 GB RAM или повече (режим Lite при по-малко), няколко GB свободно място
за модела. Видеокарта (NVIDIA или AMD, 4 GB+) не е задължителна, но прави локалния ИИ бърз. Интернет е нужен само за
настройката, обновленията, облачния чат по избор и проверките в интернет, които сами поискате. Програмата разбира и
отговаря на български, а прозорците, настройката, менютата и бележките ѝ също са на български (Настройки > Възможности >
Език). С „провери целия компютър“ проверява целия компютър и показва доклад.

## Features

A placeholder character in the corner of the screen. Click it to chat in a speech bubble: the local model
finds files on your computer, and optional free cloud chat handles conversation.

- **Click** the character: open or close the chat bubble (Esc or clicking elsewhere also closes it).
- **The chat bubble** is a speech balloon with a tail pointing at the character, outlined in the character's Normal
  color. Your messages are tinted notes on the right; replies are plain text at full width (mark any part to copy it).
  **Enter** sends, **Shift+Enter** starts a new line, **↑** in an empty box brings back your last message. A new chat
  starts with suggestions to try. The dot by the name is green when everything works, amber when an optional part
  (cloud chat, Everything) is failing, red when something needed is missing (with a line saying what); hover it for
  details. **⋯** has New chat, Check again, Open data folder and Settings. Found files are rows with their kind, folder
  and date; cards that need your decision (sending to the cloud, the weekly review) have an amber edge.
- **Drag** it anywhere; it snaps to screen edges and remembers its spot (`placement.json` in the data folder).
- **Right-click** it, or use the **tray icon**: settings, open data folder, hide for 1 hour, quit.
- **Characters:** Settings > Character picks the Blob (default), the Robot or the Cat, all drawn by the app in your mood
  colors. **Create my own** makes an empty character in `characters\<name>\` with one folder per mood; fill them in
  Settings (Choose… per mood: an animated GIF, or PNG frames) or drop files in by hand. Only Normal (Idle) is needed;
  other moods use it with a glow in the mood's color plus the usual label. The optional **Cursor nearby** slot (`Noticed`)
  plays instead of Normal while the mouse pointer is close, since custom characters have no drawn eyes to follow it. Pictures are shrunk to 256 px; up to 240 frames
  per mood; PNG frame speed is in the character's `character.json`. Replaced or cleared files go to the Recycle Bin.
- **Sharing characters:** Settings > Character > **Export…** saves one `.assistant-character` file (a zip of the folder,
  with an optional author, description and glow colors). **Import a character file…**, or double-clicking one in the
  installed app, shows a preview first. Only GIF/PNG pictures, `character.json` and `README.txt` are taken from it, into
  a new folder (never over an existing one), with size limits (30 MB a file, 200 MB a character); nothing in it is run.
- **Settings** (right-click, tray or ⋯ in the bubble), as pages on the left: **Character** (look, colors, size from 40% to 300% with a slider or typed exactly, life),
  **Chat bubble** (light or dark, which also applies to menus and Settings; text size), **Voice**, **Features** (web
  search, activity log, game mode, hand-raise, screensaver), **Performance**, **Privacy and cloud** (cloud keys, what
  the cloud may know, deleting your data) and **Startup and updates**. Changes show up live; Cancel puts everything
  back. Saved in `config.json` (the `appearance` part holds the look).
- **One look everywhere:** the bubble, menus (the character's and the tray's), Settings and the setup wizard share the
  same colors and controls, follow the light or dark theme, and use the character's Normal color as their accent.
  The typeface is [Onest](https://github.com/simpals/onest), bundled with the app (Latin and Cyrillic).
- Its color and label show what it's doing: thinking, found it, hmm? (nothing found), tired (cloud unavailable), zzz (idle 10 minutes), ! (hand raised), ! weekly review (waiting for you), listening…, speaking, time's up!.
- **Activity log:** which app and window title is in front, and for how long, in `activity\<date>.jsonl`. Idle time,
  the assistant itself and anything in `exclusions.json` are not recorded. Ask "what was I working on today?".
  Turn it off with `"activityLogging": false` in `config.json`.
- **Game mode:** a fullscreen game (or fullscreen video, or a presentation) hides the character, unloads the local
  model from the GPU and sends chat to the cloud only. Add undetected games to `gameExecutables` in `config.json`.
- **7-day retention:** `activity\`, `feedback\` and `sent\` files older than 7 days are deleted automatically.
- **Memory:** say "remember that my CV is in D:\Jobs" or "remember I like short answers"; ask "what do you know about me?";
  say "forget my CV folder". Facts live in `memory\about-me.md`, `preferences.md` and `places.md`, one line each
  starting with `- `, and edits apply right away. Only `preferences.md` is sent with cloud chat (plus, if you turn on
  **Let cloud chat know about me** in Settings > Features, your name and the `about-me.md` facts that share words with
  the message); `places.md` never leaves this computer, and "remember…"/"forget…" messages are never sent to the cloud.
  The local model gets up to 3 saved facts that share words with each message, so it can use them without being asked.
- **Remembers past chats** (kept 7 days): 2 minutes after the bubble closes, the local model writes a line or two
  about the chat to `conversations\<date>.md` (needs at least two messages; not in game mode or Lite). The local model
  sees the notes that match a new message, and "what did we talk about yesterday?" / `за какво говорихме вчера` lists
  them. Never sent to the cloud; edit or delete the files any time.
- **👍 / 👎** under replies: saves the question, the answer and who answered in `feedback\ratings-<date>.jsonl`
  (kept 7 days), so bad answers can be looked at.
- **Weekly review:** once a week the character shows "weekly review"; open the bubble to Keep (or edit, then Keep) or
  Forget up to 5 facts noticed in the activity log. Unanswered after 2 days means forgotten. State is in `review.json`.
  The tray menu's **Weekly review now** runs it early (it needs a few days of activity to find anything).
- **Hand-raise:** a silent "!" when you seem stuck: going back and forth between an app and search pages
  (3 times in 5 minutes), or switching windows a lot and then sitting still in one. Open the chat to see why; ignored,
  it lowers after 30 seconds. Every hand-raise is logged in `feedback\<date>.jsonl`; after 3 ignores in a row,
  `searchLoopTrips` or `stuckSwitches` in `config.json` goes up by one. Turn it off with `"handRaiseEnabled": false`.
- **Calendar** (Settings > Calendar and mail; English and Bulgarian): "what's on my calendar today?", "what do I have
  tomorrow?", "am I free on Friday?", "when is my next meeting?" (`какво имам утре в календара?`). The app fetches the
  calendar's private iCal link (Google Calendar's "Secret address in iCal format", Outlook's published ICS link; HTTPS
  only, kept 10 minutes) and answers by code (`IcsCalendar`, `CalendarAnswers`): timed and all-day events, time zones,
  daily/weekly/monthly/yearly repeats with skipped dates. Not handled: single moved occurrences of a repeating event
  and rules like "last Friday of the month". Read-only by nature.
- **Mail** (same page): "any new emails?", "did Ivan reply?", "emails from the bank" (`имам ли нова поща?`,
  `писа ли ми Иван?`). Read-only IMAP through [MailKit](https://github.com/jstedfast/MailKit) with an app password
  (Gmail, Yahoo, iCloud, abv.bg, mail.bg and most others; **not Outlook.com**, which no longer allows app passwords).
  Only envelopes are fetched (sender, subject, date); no message is opened or marked as read, and nothing can be sent.
  "Did Ivan reply?" only counts as a mail question while a mailbox is connected. **Several mailboxes**, each with a
  label the user picks ("work", "personal"): a question looks in all of them (each line says which) unless it names one
  ("any new work emails?", "did Ivan reply on my work email?", "emails from the bank in personal"); they are read at
  the same time, and one that can't be reached is named while the others still answer.
  Calendar links and the mail password are saved encrypted (DPAPI) in `config.json`; neither is ever logged, and
  calendar and mail answers never go to cloud chat (it may only be told that the last answer was about the calendar or
  mail; see the cloud section).
- **Routines:** "every morning at 8 tell me what's on my calendar today", "every weekday at 9: any new emails?",
  "every friday at 17:00 back up my files" (`всеки ден в 8 кажи ми какво имам днес`); "my routines", "delete routine 2".
  At that time the question is asked as if typed (anything the assistant can do) and the answer shows as a note or in
  the chat. Once a day each; missed because the PC was off, a game was running or the chat was busy, it runs when it
  can the same day, and yesterday's is skipped. Kept in `routines.json`.
- **Wake word** (off by default; Settings > Voice): say the phrase, then the question, and it is asked like a
  push-to-talk question; recording stops when you stop talking (0.9 s of quiet, 15 s at most). It runs
  [openWakeWord](https://github.com/dscripka/openWakeWord)'s small ONNX models with ONNX Runtime on one CPU thread
  (`WakeWordDetector`, `OnnxWakeWord`, `WakeListener`): 80 ms of sound at a time, nothing kept beyond the last 1.3 s,
  nothing written to disk, and the log only counts wakes. The microphone is closed, not just ignored, in game mode,
  while the PC is locked and while another app is recording (a call), and it doesn't listen to its own voice.
  The phrase is **"Hey Jarvis"** (openWakeWord's ready-made model, downloaded on first use with the two shared
  models, about 3 MB; that model's licence is CC BY-NC-SA 4.0, so it is not part of this repository) until the app's
  own **"Hey Assistant"** model is trained: see `docs\wake-word-training.md`. **Speaking Bulgarian:** Settings > Voice >
  Language you speak to it switches Whisper to the multilingual `small` model (about 466 MB, downloaded on first use);
  the English models can't hear Bulgarian.
- **Voice:** hold **Ctrl+Alt+Space** while talking and let go when done. Speech is turned into text on this computer
  (Whisper base.en on the CPU; the ~140 MB model downloads to `%LocalAppData%\Assistant\models` on the first press),
  and the reply is read aloud: with a natural Piper voice (US female, US male or UK female; Settings > Voice
  downloads Piper and the voice once, about 86 MB, into `%LocalAppData%\Assistant\piper`), or with a Windows voice.
  Replies in Bulgarian are read by a Bulgarian Piper voice ("Dimitar", about 64 MB, downloaded the first time one is
  spoken). Typed questions stay silent. Audio is never saved. Closing the
  bubble or pressing the keys again stops the voice. Settings: `pushToTalkKey`, `voiceName` (e.g. "Zira"),
  `voiceRate` (-10 to 10), `voiceEnabled`. Off in game mode.
- **Screensaver:** a few minutes before Windows turns the screen off (its own "turn off my screen after" setting),
  the character bounces around the main screen over the desktop, changing color at each edge. Any mouse or keyboard
  input sends it back. Not during games, fullscreen video, or when a video player keeps the screen on.
  Settings > Features: on/off, how many minutes before, and "Try it now".
- **Quick answers:** "flip a coin", "heads or tails", "roll 2 dice", "roll a d20", "pick a number between 1 and 50",
  "pick pizza or sushi", "what time is it", "what's the date", "what's 12 times 7", "15% of 80",
  "set a timer for 5 minutes", "remind me in 10 minutes to check the oven", "how much time is left", "cancel the timer".
  Answered instantly by code, not the model (a model can't be random, doesn't know the time and gets sums wrong),
  and they work in game mode too. Timers are said aloud when due and are lost if the app quits.
- **Performance profiles** (setup wizard recommends one from the hardware; Settings > Features changes it after a restart):
  **Full** (local model on the graphics card, stays ready 5 minutes), **Balanced** (small model on the processor that
  leaves memory after 2 minutes, tiny.en speech recognition) and **Lite** (no local model: the router and tools answer
  direct requests, plain chat uses the cloud, screen reading off, 15 fps and still when idle). In every profile the model
  starts loading when the chat bubble opens, and the speech model leaves memory 90 seconds after the last question.
  Privacy is the same in all three. Settings > Features shows what each part uses right now (the assistant, the local
  model and what Ollama has loaded, Piper while speaking, Everything), and the developer log records it every 10 minutes.
- **Follow-ups** (English and Bulgarian): the last few exchanges are kept in memory for 10 minutes (never written to
  disk), so "and tomorrow?" after a calendar answer, "Discord?" after a mail question, "open it", "open the second one",
  "show it in the folder", "a folder, perhaps?" or "which one is just a folder?" after a file search are understood.
  Code handles the common ones; with a local model, anything else the rules miss is reworded by it into a full request
  ("what about yesterday?" → "what's on my calendar yesterday?") and then answered by the rules as usual. The rewording
  stays on this computer: cloud chat only ever gets your own words.
- **Instant answers for clear requests:** "find my CV", "where are my tax files", "documents I edited today",
  "what did I do today?", "how long did I spend in Unity?", "what's my name?", "remember that…", "forget…" and
  "look at this" go straight to the right tool, decided by code: no model call, and the reply is built from the result,
  so nothing can be made up. Anything less clear still goes to the model. These also work in game mode
  (except looking at the screen).
- **Doing things on the PC** (English and Bulgarian, answered by code, no confirmation unless noted):
  "open Spotify" / "launch Discord" (any app in the Start menu; a choice of buttons when several match), "open Downloads"
  or a folder saved with "remember…", "open YouTube" / "go to github.com" (an installed app wins over a website, except
  weak matches for well-known sites), "search the web for …" (Google, DuckDuckGo or Bing: Settings > Features),
  "volume up/down", "set volume to 30", "mute", "pause", "next song", "open Bluetooth settings" (Windows Settings pages),
  "Windows settings", "settings" (the assistant's own), "lock my PC", "dark mode" / "light mode", "take a screenshot"
  (the whole screen, saved in Pictures\Screenshots; the character steps aside first; not in game mode), and
  "empty the recycle bin" (asks first, with the item count and size). Bulgarian: `отвори …`, `потърси в интернет …`,
  `намали звука`, `звука на 30`, `пауза`, `следваща песен`, `заключи компютъра`, `тъмен режим`, `направи скрийншот`,
  `изпразни кошчето`. No key presses are simulated: volume goes through Windows' audio interface, media control through
  a Windows command message. "open my CV" isn't an app, folder or website, so file search answers it as before.
- **Bulgarian:** what the app itself answers is in the language of the message (`ReplyLanguage`), buttons included. The
  windows, setup, menus, tray and notes are in English or Bulgarian: Settings > Features > Language (same as Windows,
  English or Български; applies after a restart), also chosen on the first setup page. The list of changes stays in English.
- **Something's wrong** (English and Bulgarian): the wrench at the top of the chat, the first suggestion in a new chat, the
  tray menu, or saying so ("something's wrong", `нещо не е наред`). It lists everyday problems as buttons, so nobody has
  to know what to type. Each one is checked by code on this computer and answered in plain words, in the language it was
  asked in, with the fixes as buttons. Nothing changes without a press. Except for the full check-up (below, the last
  button), nothing needs administrator rights and nothing goes to a model or the internet. Each can also be asked for:
  - "Word isn't responding" / "an app is stuck" / `програма заби`: finds the stuck window. **I'll wait** or **Close it now**,
    which asks first, because what wasn't saved is lost.
  - "why did my PC restart?" / "I got a blue screen" / "why did Word crash?" / `имах син екран`: read from Windows' own event
    log (the last 14 days): an update, a blue screen (its code explained), a power cut, heat or an empty battery.
  - "no sound", "they can't hear me", "my camera isn't working", `няма звук`: which device is used, muted or very low volume,
    other outputs, Windows' privacy switches, who is using it now, and Windows' problem code for it.
  - "I can't print" / `принтерът не печата`: offline, out of paper, stuck documents, or "print to PDF" being the default.
    Buttons make another printer the default or cancel your own waiting documents (asks first).
  - "I can't delete report.docx" / `не мога да изтрия файла …`: which program has it open (Windows' Restart Manager), or that
    it's read-only, not yours, or on a locked drive. Nothing is deleted or unlocked for you.
  - "the update failed" / "what does error 0x80070005 mean?" / `актуализацията не става`: Windows Update's history, a waiting
    restart, free space, failed installs, and about 45 error codes in plain words. A code it doesn't know isn't guessed.
  By itself, it says so when an app has been stuck for 20 seconds, and once after the PC stopped unexpectedly (Settings >
  Features). Not during games: there, no program is looked into.
- **Full check-up** (English and Bulgarian): "check my whole PC", "run a full diagnostic", "is my computer healthy?",
  `провери целия компютър`, or the last button under Something's wrong. A report window fills in as it goes:
  - Hardware (processor, memory, disks, graphics, battery, devices, network), Windows, security, backups, crashes,
    startup apps and apps too heavy for this PC, checked by code.
  - Newer versions of your apps through winget, with **Update** buttons (goes online; an app's installer may show
    Windows' permission question).
  - The local model's opinion (not in Lite mode). The results never go to the cloud.
  - Microsoft Defender's quick scan, which you can skip. Defender removes what it finds, as always.

  **Copy the report** gives it as plain text. It doesn't start during a game. Once a week it also takes a quiet look by
  itself (hardware, Windows, security and apps on this PC only; no winget, model or scan) and speaks up only when
  something needs attention. Settings > Features turns that off.
- **PC check-up** (English and Bulgarian, answered by code on this computer, nothing sent anywhere):
  - "why is my PC slow?" / "what's using my RAM?" / `компютърът ми е бавен`: what stands out (memory, processor or a full
    system drive), the apps using the most, the apps that start with Windows, and a reminder to restart after a few days.
    Buttons: **Close** a heavy app (each window gets the same "close" as clicking X, so it can still ask to save; not
    offered during a game), **Don't start … with Windows** (switched off the way Task Manager does it, with **Turn it back
    on**; apps installed for all users go through Settings > Startup apps, which needs administrator rights).
  - "my disk is full" / "free up space" / `освободи място`: free space per drive, temporary files, installers in
    Downloads older than a month, the Recycle Bin and your biggest files (over 1 GB, found with Everything; shown as
    cards, never deleted by the app). Buttons: **Delete temporary files** (only ones untouched for a day; files in use
    stay), **Move old installers to the Recycle Bin** (restorable until it's emptied), **Empty the Recycle Bin** (asks
    first), **Open Storage settings** (Windows' own clean-up for update files).
  - "my internet isn't working" / "why is my internet slow?" / "websites won't load" / `нямам интернет` /
    `бавен интернет`: checks step by step like a technician and says where it breaks: on a network at all (and the Wi-Fi
    signal), an address from the router, the router answering, the internet beyond it answering (1.1.1.1 and 8.8.8.8),
    website names being found (DNS), and websites loading (the same small test Windows makes at msftconnecttest.com,
    which also spots hotel and café login pages). It names a VPN or a proxy if one is on. Buttons as fit: **Open the
    login page**, **Clear the DNS list** (no administrator rights needed), **Test the speed**, Wi-Fi, network and proxy settings. "My database connection"
    and "neural network" aren't caught.
  - "speed test" / "how fast is my internet?" / `скоростта на интернета` (or the check-up's button): ping, download and
    upload, measured against Cloudflare like speed test sites do: six transfers at once, the first 1.5 seconds left out
    while the connections speed up, at most 8 seconds each way, or 300 MB down and 150 MB up. Only when asked. "My
    internet speed is so slow" is a complaint, so it gets the whole check-up instead.
- **Backups** (Settings > Backups, or the chat): copies of Documents, Desktop and Pictures (and any folder you add,
  "also back up D:\Projects") to a USB or external drive, or any folder (a OneDrive folder works too). They're plain files
  in `Assistant Backup\<PC name>\Current`, openable without the app; when a file changes or is deleted on the PC, the
  backup's previous copy moves to `Older versions\<date and time>` and is kept 30 days, so a mistake or ransomware can
  be undone. Only new and changed files are copied; files in use are tried again next time; OneDrive files that are only
  in the cloud aren't downloaded for it; tool folders (`node_modules`, `.vs`) are left out; a full drive is caught before
  anything is copied. It runs by itself once a day when the drive is plugged in (found again if its letter changes), in
  the background, and the character reminds you after 7 days without a backup; the first time, it offers once to set
  backups up. In the chat: "back up my files" (with buttons for each plugged-in drive if it isn't set up yet), "when was
  my last backup?", "set up backups", `направи резервно копие`. A single file: "make a backup of my CV on the desktop",
  "copy report.docx to the USB", `копирай CV-то на флашката`: found like "find my CV" (a saved place first), copied
  next to anything already there ("CV (copy).pdf"); buttons when several files match; Desktop, Documents, Downloads
  (small typos are fine), saved places, "the USB", a drive letter or a full path. Nothing goes online. Tested in `tests\Assistant.Checks`
  on real folders: changes, deletions, a missing folder and old versions expiring.
- **Moving and making files** (English and Bulgarian): "move my CV to Documents", "rename it to CV 2026", "make a folder
  called School on the desktop", "create a Word document called Essay", "export my to-do list to the desktop", "put a
  shortcut to Spotify on the desktop", "zip the daskalo folder", "unzip it to the desktop", "make a copy of CV.pdf
  called CV old". "It" is the file just found or just changed; "the latest file I've downloaded" is the newest file in
  Downloads. Each change shows a card first (Settings > Features > "Automatic" skips it), never overwrites anything
  (a taken name becomes "name (2)") and has Undo, also "undo that" for 7 days (`file-changes.json` in the data folder).
  Windows', programs' and the app's own folders, hidden folders, drives and main folders are never touched. Before
  unzipping, Windows Security scans the zip and the names inside are checked: a threat, paths outside the folder or a
  zip bomb stop it, and programs inside are named, with a card even in automatic mode. Unzipped files keep Windows'
  "from the internet" mark. Word, Excel and PowerPoint files are
  empty ones that come with the app (`src\Assistant.App\Blank`, made with python-docx, openpyxl and python-pptx), so
  they need no Office; other types use Windows' own "New" templates.
- **Notifications** (English and Bulgarian): "any notifications?", "any new Discord messages?", "what did I get on
  Viber?" list what Windows' notification centre holds, read on this PC after you allow it once (Windows asks). New ones
  show in the speech bubble ("You've got a new message from Ivan on Discord: hey, you on?"; anything else just its main
  line) and can be read aloud (Settings > Voice > "Read new notifications out loud"). Viber shows its own pop-up instead,
  so it's only "You've got a new message on Viber". **During games** only chat messages and finished downloads come
  through: the character peeks in from the screen's edge, the voice says it, or both (Settings > Voice > During games).
  Chat apps hold their notifications back in a game, so then their flashing taskbar button tells instead (which program
  flashed, nothing else). **While League or Valorant is open** (Settings > Startup and updates), the app restarts with
  only this: no chat, file search, screen, keys, microphone or local model, and Riot's programs are never touched; it
  comes back in full when the game closes. What notifications say never goes to the cloud or the log.
- **Show me where to click** (English and Bulgarian): "where is the save button?", "I can't find the share button",
  "where do I click to change the font?", "how do I make the text bigger in this app?" (`къде е бутонът за запазване?`,
  `покажи ми къде да натисна, за да сменя шрифта`). The app reads the controls of the window you were using through
  UI Automation (what screen readers use; at most 1,500 controls or 2 seconds) and draws a pulsing ring around the right
  one for 12 seconds. The ring is a click-through window that never takes focus, and **nothing is ever clicked or typed
  for you**. A name is matched by code (`GuideMatch`: the same name, its start, a typo, or the word in the other
  language, so "запазване" finds "Save"); two that fit become buttons to choose from. A task is given to the local
  model with the names of the controls, and it picks where to start; **Next step** looks again after you clicked.
  When that gives nothing, cloud chat is offered with a card showing exactly which names would be sent (delete any
  line first); nothing goes until **Send**. **I can't see it** sends the character over to stand next to the control.
  Games, fullscreen windows and anything in `exclusions.json` are never looked at, programs running as administrator
  can't be read, and a menu that is closed can't be seen into (open it, then ask). Tested in `tests\Assistant.Checks`
  on a made-up window (`cases\windows\editor.json`).
- **Notes, to-do list and reminders** (English and Bulgarian, answered by code, private like memory, never sent to the cloud):
  - "note: the wifi password is on the router", "show my notes", "notes about wifi", "delete the note about wifi"
    (`бележка: …`, `покажи бележките`). Kept in `notes.md`, one dated line each.
  - Adding: "add milk to my list", "put homework on my tasks", "new task call the bank", "todo buy milk"
    (`добави хляб в списъка`, `добави задача …`). Checking: "my list", "what do I have to do?", "what's left?",
    "anything to do?" (`какво имам за правене`, `какво ми остава`, `моите задачи`). Ticking off: "cross off milk",
    "milk is done", "I'm done with the homework", "done: milk" (`зачеркни хляб`, `хляб е готово`, `свърших с …`).
    "clear finished tasks" (`изчисти готовите`). The list shows as a
    checklist in the chat; ticking a box saves at once. Kept in `todo.md` as Markdown checkboxes (`- [ ] task`), so any
    notes app can edit it too.
  - "remind me at 18:00 to study", "remind me tomorrow at 9 to call the bank", "remind me on Friday at 10 …",
    "remind me to … in 2 hours", "what are my reminders", "cancel the reminder about the bank"
    (`напомни ми утре в 9 да …`, `напомни ми след 2 часа да …`). The reply says the exact time it set. Timers and reminders
    are kept in `reminders.json`, so they survive a restart; one due while the app was closed is announced at the next
    start ("While I was off, you missed: …"). When one is due: the bubble, the "time's up!" mood, voice, and a Windows
    notification (seen even when the character is hidden).
  - "note …" phrases now go to notes; "remember …" still goes to memory.
- **Help with selected text:** mark text anywhere with the mouse, right-click the character > **Help with selected text**.
  A card shows what was picked up, with **Explain, Summarise, Translate to English / Bulgarian, Fix grammar, Make shorter**
  or your own question; answers have a **Copy** button. Typing "translate this", "summarise this", "explain the selected
  text" or `преведи това` in the chat does the same. The marked text is read through Windows' accessibility interface
  (no simulated key presses, the clipboard is never changed), web pages first (not the browser's address bar), with a
  second look when Chrome or Edge is slow to share the page; apps that don't share it (Discord) use text copied in the
  last two minutes, and the card says so. The local model answers (up to 2,500 characters, 1,200 for
  translations and rewrites, whose answer is as long as the text); **Ask cloud chat instead…** shows exactly what would
  be sent first. Not in game mode, not from windows in `exclusions.json`, and never added to the chat history.
- **Is this a scam?** Mark a message, email or link and press **Is this a scam?** on the card, or type "is this a scam?"
  (`това измама ли е?`), or paste the message with the question before or after it ("is this legit: https://…").
  First, code on this computer lists the warning signs it finds (a rush or a threat, a request for passwords, codes or
  card details, a small fee to release a parcel, an unexpected prize, gift cards or crypto, a remote-control app,
  "new number" asking for money, "verify your account", guaranteed profit) and where the links really go (an address
  pretending to be a brand, a shortened link, a bare number, look-alike letters, endings like .top). Then a verdict:
  with cloud chat connected, the card shows exactly what would be sent (remove anything private first) and waits for
  **Send**; otherwise the local model weighs it. Every verdict ends with the same advice, written by the app, not the
  model: don't click, reply or pay; go to the company's own app or site. The signs and the requests that start a check
  are tested in `tests\Assistant.Checks\cases\scam.txt`.
- **It feels alive** (Settings > Character > Life, every part can be turned off; all of it stops during a game and none
  of it opens the chat):
  - **Petting:** move the mouse back and forth over it and hearts float up; **double-click** it for a little hop ("boop!").
  - **Idle animations:** now and then it blinks, looks around, stretches or hops; late at night it yawns. Not in Lite or
    with calm animations (those keep only the blink).
  - **Reactions:** a finished download ("download done: file.zip", click the label to show it in Explorer; only file
    names in Downloads are seen, nothing is opened), a low battery (20 % or less, once until it's plugged in), plugging
    in, and "welcome back!" after 20 minutes away or a game.
  - **Break reminder:** after an hour at the PC (30 min to 2 h, or off) it stretches and asks "time for a break?".
    A 5-minute pause starts the count over; games don't count.
  - **Seasonal hats** on the Blob, the Robot and the Cat: a pumpkin on 31 October, a Santa hat 20–26 December, a party
    hat on New Year's Eve and Day, and on your birthday, only if you told it to remember it ("remember my birthday is
    14 March"); then it also says happy birthday once that day.
  - **Walking around** the bottom of the screen every few minutes: off by default, since it can be distracting.
- **Accurate answers** (cloud chat): your saved facts come first: a question whose key words are all in something
  you saved ("who is Kris?", "when is the exam?") is answered from those facts on this computer, with **Look it up**
  under it for when you meant the world. Otherwise a question about the world is looked up on Wikipedia (Bulgarian
  for a question in Cyrillic, English otherwise; only the search words go there) and the relevant parts of the article
  go with the question, so the model answers from them; the articles are listed under the answer. Small talk,
  follow-ups ("is this…?"), advice and questions about you or the assistant aren't looked up, and an article that isn't
  about the question is left out. If they don't say, it says so
  instead of guessing, and **Search the web** under the answer lets Groq's own web search look further (slower, and it
  uses far more of the free limit: one searched question can take 30,000+ tokens). If cloud chat doesn't answer a
  factual question, the small offline model doesn't guess: "Try again" asks once more. Maths, logic and code questions
  get more thinking time, room for a full answer and Python for exact sums. Code is shown in its own monospace box
  with a Copy button. Settings > Privacy and cloud turns the lookups off.
- **Custom shortcuts:** a key combination runs anything you'd type ("Alt+S" → "open spotify", "Ctrl+Alt+P" → "pause").
  Settings > Shortcuts, or say "make Alt+S open Spotify", "remove the Alt+S shortcut", "my shortcuts" (Bulgarian
  too). Quick results show as a note on the character; answers open the chat. Registered with Windows like
  push-to-talk (not a keyboard hook); paused while a game runs, so games get the keys.
- **What's new:** after an update, a note on the character and a card in the chat with the highlights; everything is
  in Settings > What's new (from `CHANGELOG.md`, which is also each GitHub release's notes). Updates: install
  automatically (default), tell me first, or off (Settings > Startup and updates).
- **Copying from the chat:** any part of a message can be marked with the mouse and copied (Ctrl+C or right-click).
- **Looking at the screen:** ask "look at this" or "what does this error mean?" and the local model looks at the window
  you were using (never the whole screen) and answers. The picture stays in memory, is never saved and never goes
  to the cloud. Windows in `exclusions.json` and minimized windows are refused. A green "Looked at:" line shows which window.

- `src/Assistant.Core`: the logic, no WPF. Ollama client, tool-calling loop, tools, file search (Everything, Windows Search), memory, activity, voice, setup (hardware check, embedded Ollama), data folder, diagnostic log.
- `src/Assistant.App`: thin WPF shell. The overlay character, chat bubble, tray icon and the once-a-second foreground watcher.

## First run: the setup wizard

On first start (or tray > **Run setup again**) a wizard sets everything up, so nobody downloads anything by hand:

1. **Welcome:** the language (English or Български), what stays private, and whether to keep the activity log.
2. **Brain:** checks the graphics card and picks the model, listing each with its download size (NVIDIA 4–7 GB:
   `qwen3.5:2b`, 2.7 GB, with the smarter `qwen3.5:4b`, 4.0 GB, to try; 8 GB+: `qwen3.5:4b`; no usable GPU:
   `qwen3.5:0.8b`, 1.3 GB, on the CPU, cloud recommended). On a 4–7 GB card a card in the chat later offers to try 4B:
   it is downloaded and timed on this PC, kept only if a typical answer takes at most 3 seconds (then the old model is
   deleted), and deleted again otherwise. Uses an Ollama that is already installed if there is
   one; otherwise downloads the app's own copy to `%LocalAppData%\Assistant\ollama` and runs it on port 11435, with
   models in `%LocalAppData%\Assistant\ollama-models`. Progress bars throughout.
3. **File search and voice:** offers to install Everything (otherwise Windows Search is used) and to download the
   speech model now.
4. **Cloud chat (optional):** Groq recommended, OpenRouter as the alternative, with a Check button for the key.
5. **Done:** a few tips, and the assistant appears.

Cloud keys are saved encrypted for the Windows user (DPAPI) as `"dpapi:..."` in `config.json`.

## Making an installer

**Releases** are built on GitHub: Actions tab > **Release** > Run workflow > type the version (e.g. `0.3.5`) > Run workflow.
It publishes, packs and uploads the release with GitHub's own token (no personal token needed), and keeps the installer
with the run for 14 days. Only these builds are code-signed (see the [code signing policy](https://ciberwarrior39-sys.github.io/Assistant/code-signing.html)).

**Test builds** on your own PC:

```
.\build-release.ps1 -Version 1.0.0
```

This publishes the app self-contained (the other PC needs no .NET) and packs it with Velopack into
`Releases\DesktopAssistant-win-Setup.exe`: one file to share. Installing needs no admin rights and adds Desktop and
Start menu shortcuts; the first start opens the setup wizard.

- **Updates:** add `-Repo https://github.com/<you>/<repo>` and the app checks that repository's GitHub Releases once a
  day, downloads new versions quietly and installs them on the next start (or tray > Restart to update). Add
  `-Token <GitHub token>` to upload the release too. Bump `-Version` every time.
- **Start with Windows:** on by default in the installed app (Settings > Features, or Task Manager > Startup apps).
  The icon is the blob (`src\Assistant.App\assistant.ico`), used by the exe, its shortcuts, the tray and the installer.
- **Uninstall** (Windows Settings > Apps) removes the app, its own Ollama, models and logs (`%LocalAppData%\Assistant`),
  but keeps `Documents\Assistant`. Settings > Privacy and cloud > "Delete all my data" removes that too.
- **SmartScreen:** the installer isn't code-signed, so Windows shows "Windows protected your PC" the first time.
  Click More info > Run anyway.
- **Download link and page:** the README's download link always points at the newest
  `DesktopAssistant-win-Setup.exe` (GitHub's `releases/latest/download/` address), so it never needs changing.
  The download page is `docs\index.html` (English and Bulgarian), served by GitHub Pages: repository
  Settings > Pages > Deploy from a branch > `main`, folder `/docs`. It shows the newest version number by itself.

## Reviews on the download page

The download page (`docs/index.html`) shows the installer's download count (all versions together, from GitHub's
public release list) and a **Reviews and feedback** section. The section stays hidden until it's set up, in the
script near the end of `docs/index.html`:

- **Public reviews** (`repoId`, `categoryId`): GitHub Discussions shown through [giscus](https://giscus.app), loaded
  only when a visitor clicks "Show reviews". Needs Discussions turned on, a `Reviews` category (Announcement format),
  and the giscus app installed on the repository; giscus.app then shows both IDs. Reviews can be hidden or deleted
  in the repository's Discussions tab.
- **Private feedback** (`feedbackForm`): the share link of a free form (for example Tally) for people without a
  GitHub account. Only you see the answers.

## The new website (goes live with 1.0.0)

`src\Assistant.Web` is the site that replaces the download page: ASP.NET Core MVC, in English and Bulgarian. Until then
`docs\index.html` stays the live page, and nothing publishes the new one.

```
dotnet run --project src\Assistant.Web
dotnet run --project src\Assistant.Web -- --export ..\..\publish\site
```

The first command shows it at http://localhost:5000. The second saves every page as a plain file in `publish\site`
(the path counts from `src\Assistant.Web`), so any free host that only serves files can hold it; it stops with an error if
a link leads nowhere. The files expect to be at the top of an
address (`name.pages.dev`), not in a folder of one.

- The name, the download link and the address are in `Site.cs`. With `Address` filled in, the export also writes the
  sitemap and the tags search engines use to tell the two languages apart.
- Error codes, blue screens and What's new come from the app's own code and `CHANGELOG.md`. Privacy and code signing
  are read from `docs\*.html`, so change them there.
- Its fonts, Unbounded and Onest, are under the SIL Open Font License 1.1 (`wwwroot\fonts`).

## License

[MIT](LICENSE). The bundled Onest font is under the SIL Open Font License 1.1 (`src/Assistant.App/Fonts/OFL.txt`).

## Requirements (development)

- .NET 10 SDK
- `lib\Everything64.dll` from the Everything SDK (not committed; see `.gitignore`)
- Ollama, Everything and the models are set up by the wizard

## Run

```
dotnet run --project src\Assistant.App
```

## Checks

```
dotnet run --project tests\Assistant.Checks
```

Sends every message in `tests\Assistant.Checks\cases\routing.txt` through the assistant and checks which part of it
answered (a quick answer, a tool, saved facts, cloud chat with or without a lookup, the local model). The models,
Wikipedia and Windows are stand-ins, so it takes a second and nothing leaves the computer. When the assistant handles
a message wrongly, add a line for it there (`expected route | the message`), then change the rule until it passes.

```
dotnet run --project tests\Assistant.Checks -- --ask
```

Sends the everyday messages in `tests\Assistant.Checks\cases\ask.txt` through the same assistant, but with the real
cloud chat (your own key from `Documents\Assistant\config.json`) and the real Wikipedia, to see how the model itself
answers and which buttons it offers. Actions, files, the screen and the local model are still stand-ins, so nothing is
done to the PC and nothing of yours is sent: only the made-up messages, logged in `Documents\Assistant\sent` like
any other. It waits between questions to stay inside the free limit (about 10 minutes) and writes `ask-results.txt`.

## Optional: smarter chat with a free cloud model

Plain conversation goes straight to the cloud model when a key is set up, without waiting for the local model: Groq's
`openai/gpt-oss-120b` (when its per-minute quota runs out, `llama-3.3-70b-versatile` answers for 2 minutes). A message
that mentions files, folders, the screen, memory, activity, notes, tasks, reminders or past chats, or that touches a
saved fact, goes to the local model first, and anything that uses a tool stays on this computer. Both models are told
the date and time. After an answer that stayed on this computer (calendar, mail, files, notes, memory…), the next
cloud request carries only a note saying what it was about ("their calendar"), never what was asked or answered, so a
follow-on question gets "I can't see your calendar, tell me about it" instead of a guess (Settings > Privacy and
cloud turns it off). Every request is logged in `Documents\Assistant\sent\`.

1. **Groq (recommended):** most free volume. Sign up at console.groq.com (needs phone verification), create an API key.
2. **OpenRouter (alternative):** signs up without a phone or card, but only about 50 free requests a day.

Add the key in the setup wizard or in Settings > Features (it is stored encrypted), then restart.
With both set, Groq is tried first and OpenRouter takes over when Groq's free quota runs out.

## Where things are

| What | Where |
| --- | --- |
| User data (memory, logs, config) | `Documents\Assistant\` |
| Settings | `Documents\Assistant\config.json` (restart after editing) |
| Everything sent to a cloud model | `Documents\Assistant\sent\` |
| Notes about past chats (7 days) | `Documents\Assistant\conversations\` |
| Developer log (errors, timings, never message text; 30 days) | `%LocalAppData%\Assistant\logs\` |
| The app's own Ollama and the local model (about 3.5–5 GB; Lite can remove them) | `%LocalAppData%\Assistant\ollama\` and `ollama-models\` |
| Natural voice (the one in use, and the Bulgarian one once needed) and the speech model | `%LocalAppData%\Assistant\piper\` and `models\` |
