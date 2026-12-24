# What's new

The newest version is first. The app shows this in Settings > What's new, and each GitHub release uses its section.
Each version starts with a line "## <version> (<month> <year>)", and each change is one line starting with "- ".
The first three lines of a version are the highlights shown after an update.

## 0.9.7 (December 2026)
- **Full check-up:** "check my whole PC" (or „провери целия компютър“, or the last button under Something's wrong) looks at the hardware, Windows, security, apps that are too heavy for this PC and newer app versions (through winget, with Update buttons), and runs Microsoft Defender's quick scan, which you can skip. The local model gives its opinion (never the cloud), and everything is in a report window with "Copy the report".
- **In Bulgarian:** the windows, setup, menus, tray and notes. Settings > Features > Language: same as Windows, English or Български (applies after a restart), also chosen on the first setup page. Answers still follow the language of your message, and this list of changes stays in English.
- **Weekly look:** once a week it quietly checks this PC, on the PC only, and speaks up only when something needs attention. The switch is in Settings > Features.
- **Fixes:** „какво значи тази грешка?“ now looks at the window, and "remind me at 3" said in the afternoon means 15:00, not 03:00.

## 0.9.6 (December 2026)
- **Something's wrong:** a wrench at the top of the chat (also in the tray menu) lists everyday problems as buttons: an app is stuck, the PC is slow, it crashed or restarted, no internet, no sound, others can't hear or see you, can't print, can't delete a file, an update failed, or a possible scam. Each is checked on your PC and answered in plain words, with the fixes as buttons.
- **Stuck apps and crashes:** the assistant tells you when an app has been stuck for a while and offers to wait or close it, and explains why the PC restarted or an app crashed: an update, a blue screen (what its code means), a power cut, heat or an empty battery.
- **Answers in Bulgarian:** ask in Bulgarian and everything the assistant itself answers is in Bulgarian, buttons included: PC checks and commands, notes, reminders, timers, calendar, mail, files, backups and "where do I click". It also understands more in Bulgarian: "пусни таймер за 5 минути", "колко е часът", "хвърли монета", "запомни, че …", "забрави …" and "какво правих днес".
- **Sound, microphone, camera and printer:** finds the usual causes: muted, the wrong speakers, Windows' privacy switches, another program using the camera, "print to PDF" as the default printer, or a document stuck in the queue.
- **"I can't delete this file":** says which program has it open and offers to close it.
- **Failed updates and error codes:** explains why an update or a program didn't install, and what codes like 0x80070005 mean.

## 0.9.5 (December 2026)
- **League and Valorant:** instead of quitting when League or Valorant opens, the assistant restarts with only notifications (chat messages and finished downloads, peeked in or said), and nothing else of it runs: no chat, file search, screen, keys, microphone or local model. It comes back in full when the game closes, even with the Riot Client still in the tray.
- **Messages during games, now for real:** chat apps hold back their notifications (Discord) and pop-ups (Viber) while a game runs, so 0.9.4 missed them. Now the assistant notices their flashing taskbar button instead and peeks in or says "You've got a new message on Discord" (which program flashed is all it learns).

## 0.9.4 (December 2026)
- **Notifications during games:** chat messages and finished downloads still reach you while you play. The character peeks in from the right or left edge of the screen with the message for a few seconds and says it, or only one of the two (Settings > Voice > During games). It never takes the focus and clicks go through it, so the game keeps every key and click. Everything else waits. Discord holds its notifications back during a game, so then the assistant goes by the unread count in Discord's window title instead ("You've got a new message on Discord").
- **Bulgarian voice:** replies in Bulgarian are read by a Bulgarian voice ("Dimitar", Piper), whatever voice is chosen for English. It downloads by itself the first time a Bulgarian reply is spoken (about 64 MB). With "English and Bulgarian" chosen, speech it mistakes for another language (Bulgarian heard as Portuguese or Spanish) is listened to again as Bulgarian.
- **Viber messages:** Viber shows its own pop-up instead of a Windows notification, so its text can't be read; when one appears, the assistant says "You've got a new message on Viber."
- **Simpler notification wording:** "You've got a new message from Ivan on Discord: hey, you on?" for chat apps (in Bulgarian for a Bulgarian message), and just the main line for anything else ("Screenshot copied to clipboard"), without the app's name or the time.

## 0.9.3 (December 2026)
- **Notifications from your apps:** "any notifications?", "any new Discord messages?", "what did I get on Viber?" (or „имам ли известия?") list what Discord, Viber, WhatsApp and the rest showed, read from Windows on this PC after you allow it once. New ones also pop up in a speech bubble next to the character, on whichever side has room (not during games), and can be read out loud in the assistant's voice (Settings > Voice > "Read new notifications out loud"). What they say never goes to the cloud.
- **Chatting without internet:** when cloud chat can't be reached, only questions about facts ("who wrote…?") get "I won't guess"; ordinary chat ("do you like cats?", "tell me a joke", "what should I cook?") is answered by the local model.
- **Word, Excel and PowerPoint files without Office:** "create a Word document called Essay", "make an Excel spreadsheet called Budget", "create a PowerPoint called Talk" now make a real empty file even when Office isn't installed; it opens in Office, LibreOffice or any other program for them. No name needed: "create an empty spreadsheet" or "make a new folder on the desktop" makes "New spreadsheet.xlsx" or "New folder", like Windows does.

## 0.9.2 (December 2026)
- **Moving, renaming and making files:** "move my CV to Documents", "rename it to CV 2026", "make a folder called School on the desktop", "create a Word document called Essay" (and in Bulgarian), also on a file just found ("move the second one to the USB"). Each change shows a card first (or, with Settings > Features > "Automatic", is done right away), never overwrites anything (a taken name becomes "name (2)"), and has an Undo button; "undo that" works for 7 days, also after a restart. Windows', programs' and the assistant's own folders, hidden folders and whole drives are never touched. Word, Excel and PowerPoint files need Office installed.
- **Export the to-do list:** "export my to-do list to the desktop", "save my to-do list in daskalo" (or „запази списъка със задачи на работния плот") makes a "To-do list.txt" there, open items first, with the same card and Undo as other new files.
- **Shortcuts, zips and named copies:** "put a shortcut to Spotify on the desktop" (an app, a folder, a file or a website), "zip the daskalo folder" and "unzip it", "make a copy of CV.pdf called CV old" (and in Bulgarian). Like the other file changes: a card first, nothing overwritten, and Undo (what was made goes to the Recycle Bin).
- **Unzipping, safely:** "unzip it to the desktop", "extract daskalo.zip into Documents" (or „разархивирай го на работния плот"). Before unzipping, Windows Security scans the zip (on this PC) and the names inside are checked: a threat, files that would land outside the folder, or a "zip bomb" stop it; programs and scripts in it (and a program pretending to be a PDF) are pointed out, with a card even in automatic mode. Unzipped files keep Windows' "from the internet" mark, so Windows still warns before running them.
- **"The latest file I've downloaded":** when you don't remember the name, "unzip my latest download", "rename the last file I downloaded to Invoice", "open the latest download" (and „последния изтеглен файл") use the newest file in Downloads.

## 0.9.1 (December 2026)
- **Send the details, names hidden:** after cloud chat answers a question that follows a private answer (calendar, mail, files), a "Send what I found, names hidden…" button shows exactly what would go: that answer, with every name, email address and phone number replaced by [name 1], [email 1]… Edit it or cancel; only after Send does it go, and the real names are put back into the answer on your computer.
- **"Understood as":** when a follow-up is reworded before it's answered ("and tomorrow?"), the small line under the reply shows what it was understood as, so a wrong guess is easy to spot.
- **Picks from the list in your words:** after a file search, the local model sees the numbered list with what each item is, so "the one with Proba in it" opens the right one.
- **Bigger models for bigger graphics cards:** setup now lists qwen3.5 0.8B, 2B, 4B, 9B (6.6 GB) and 35B (22 GB) with their download sizes, recommends the biggest one that fits completely in the graphics card's memory, and says why. Picking a bigger one shows what it would cost (slow answers, a stuttering PC); the next size up can be timed from the chat after setup, as with 4B.
- **Your own colors:** Settings > Chat bubble has a third theme, Custom: pick the background and the text color, and the lines, fields and grey text are mixed from them (buttons keep the character's color). It warns when the two are too close to read.
- **No more lost changes in Settings:** closing it with changes that weren't saved (Cancel, ✕ or Esc) asks whether to save them first.
- **Settings are never lost between versions:** settings the running version doesn't know (from a newer or older one, such as a second mailbox) are kept when it saves. Before, an older version starting on the same PC could drop them.

## 0.9.0 (November 2026)
- **Follow-ups:** it keeps track of the last few exchanges, so "and tomorrow?" after a calendar question, "did he reply?" or "and on my work email?" are understood. When a message isn't recognised, the local model rewrites it into a complete request and the app tries again; this happens on your computer, and cloud chat still only ever gets your own words.
- **A smarter local model, if it fits:** setup lists the models with their download sizes (0.8B 1.3 GB, 2B 2.7 GB, 4B 4.0 GB) and marks the one for this PC. On a graphics card with 4 to 7 GB, a card in the chat offers the smarter 4B: "Try it" downloads it and times it on your PC, then switches right away if it answers within 3 seconds (deleting the old model), or deletes the download again if not. "Later" asks again in a week, "No thanks" never.
- **Found files:** after a file search, "open it", "open the second one", "open the pdf" or "show it in the folder" (and "отвори го", "второто") work on the files just shown, right away and on your computer. With several files, "open it" asks which one with a button for each. Programs and scripts still only run after you press "Run it".
- **Folders:** "find the daskalo folder" (or "намери папката daskalo") looks for folders, and "anything called daskalo?" shows folders with that name next to the files. Right after a search, "a folder, perhaps?" or "а папка?" looks again for folders. Folders open in Explorer.
- **Questions about what was found:** "which one is just a folder?", "what's in them?" or "кое е просто папка?" after a search says what each one is: a plain folder (with a couple of its files), a Visual Studio, Unity, Node or Python project, a Git repository, or for a file its type and size. Read from your disk, on your computer. Then "open the folder", "the one that's just a folder", "the project one" or "the desktop one" picks by what or where it is, and buttons for items with the same name say where each one is. Those buttons take the colour of the file cards: yellow for folders, blue for Word documents, green for spreadsheets and so on.
- **Cloud chat follows along, safely:** after a private answer (calendar, mail, files), cloud chat is told only what it was about ("their calendar"), never what you asked or what the answer said. So "is it worth going?" after a calendar answer gets "I can't see your calendar, tell me about it" instead of a guess. It's in the sent folder like everything else, and can be turned off in Settings > Privacy and cloud.

## 0.8.1 (November 2026)
- **"Hey Assistant":** the wake word now has its own phrase instead of "Hey Jarvis". It is still off until you turn it on in Settings > Voice; if it misses you or wakes by itself, move the sensitivity slider there.
- **Several mailboxes:** add as many as you like in Settings > Calendar and mail, each with a label of your own ("work", "personal"). "Any new emails?" looks in all of them; "any new work emails?" and "did Ivan reply on my work email?" in one. The mailbox from 0.8.0 is kept, labelled "personal".

## 0.8.0 (November 2026)
- **Show me where to click:** ask "where is the save button?" or "where do I click to change the font?" and a ring appears around the right control in the window you were using. It only points: it never clicks for you. Still can't see it? One button and the character walks over and stands next to it.
- **Chat that acts:** say what you want in your own words ("it's too quiet in here") and cloud chat can offer the matching action as a button: open an app, change the volume, check the PC, start a backup. Nothing runs until you press it.
- **Wake word (off until you turn it on):** say the wake phrase and then your question, no keys needed. It is heard on this computer only, and the microphone closes during games, calls and while the PC is locked. Settings > Voice also has a new choice for speaking Bulgarian.
- **Calendar and mail:** "what's on my calendar today?", "when is my next meeting?", "any new emails?", "did Ivan reply?". Connect them in Settings > Calendar and mail with your calendar's private link and a mail app password. Read-only, answered on your computer, never sent to cloud chat.
- **Routines:** "every morning at 8 tell me what's on my calendar today" and it asks itself at that time and shows you the answer. If the PC was off, it runs when you're back the same day.
- **New things to ask for:** "shut down my computer" and "restart my pc" (both ask first and can be stopped), "close chrome", "what's my battery level?", "clear my to-do list".
- **Safer saving:** settings, notes, to-dos and reminders can no longer be left empty by a crash or power cut mid-save, and settings keep a spare copy that comes back by itself.
- **Quieter logs:** the app's logs no longer contain file paths, file names or the names of apps you closed.
- **Scam check:** catches look-alike addresses such as "arnazon" and no longer flags real sites that merely contain a brand's name.
- **Fewer crashes:** a file that is busy, a failed background task or a network hiccup during an action now gives a plain note instead of an error box.

## 0.7.0 (November 2026)
- **PC check-up:** ask "why is my PC slow?" and the assistant shows what's using your memory and processor and which apps start with Windows, with buttons to close a heavy app or stop one starting with Windows (and turn it back on).
- **Backups:** your folders copied to a USB drive or any folder once a day by themselves, as normal files, with older versions of changed or deleted files kept 30 days. Ask "back up my files" to start.
- **Is this a scam?** Mark or paste a message, email or link and ask. The app lists the warning signs it finds (fake delivery fees, look-alike links, requests for codes) and gives a verdict, always with the same safe advice.
- **Internet trouble:** ask "my internet isn't working" and the assistant checks Wi-Fi, the router, the internet, website names and login pages one by one, says where it breaks and what fixes it. "Speed test" measures download, upload and ping.
- **Free up space:** ask "my disk is full" to see temporary files, old installers, the Recycle Bin and your biggest files, and clear them with one button. Installers go to the Recycle Bin first.
- **Your saved facts come first:** a question about something you saved ("who is Kris?", "when is the exam?") is answered from your own facts, on your computer. A Look it up button under it asks the web instead.
- **Fewer pointless lookups:** Wikipedia is only asked about the world. Small talk, follow-ups ("is this…?"), advice, and questions about you or the assistant are answered without it.
- **Articles that don't fit are left out:** when Wikipedia's nearest match isn't about your question, it isn't used or listed as a source.
- **"Look inside your memory"** and similar requests now show what's saved, in English and Bulgarian.
- **Takes less space:** the local model's helper no longer keeps graphics-card files for other kinds of PCs (usually 0.7–1.2 GB freed after the first answer), voices you don't use are removed, and the app's own logs are kept 30 days.
- **Switching to Lite** offers to remove the local model and free about 4.6 GB. Run setup again downloads it back.

## 0.6.0 (November 2026)
- **More accurate answers:** factual questions are looked up on Wikipedia and answered from the article, which is listed under the answer. If it isn't there, the assistant says so instead of guessing, and Search the web looks further.
- **Better at maths and code:** questions that need working out get more thinking time and room for a full answer, and sums are worked out exactly. Code is shown in its own box with a Copy button.
- **Your own shortcuts:** make any key combination run anything you'd type, like Alt+S for "open spotify". Add them in Settings > Shortcuts, or just say "make Alt+S open Spotify".
- **Marked text in Chrome:** Help with selected text now reads what you marked on web pages instead of the address bar, and only uses copied text if you copied it just now.
- **"Translate this":** typing "translate this", "summarise this" or "преведи това" in the chat works on the text you marked.
- **Update choices:** install updates automatically, be told first, or turn them off (Settings > Startup and updates). After an update you'll see what's new, like this.

## 0.5.0 (October 2026)
- **A new look:** the chat is a speech balloon pointing at the character, in the character's own color, with a new typeface and matching menus, Settings and setup.
- **Easier chat:** Enter sends, Shift+Enter starts a new line, ↑ brings back your last message, and a new chat suggests things to try.
- **Any size:** the character's size is now a percentage from 40% to 300%.
- **Settings as pages:** Character, Chat bubble, Voice, Features, Performance, Privacy and cloud, and Startup and updates.
- **A calmer start:** no false "Ollama isn't responding" warning while the local model is still starting.

## 0.4.1 (October 2026)
- **Smarter chat:** plain chat goes straight to a much stronger cloud model, without waiting for the local one.
- **It remembers past chats:** a line or two about each chat is kept for 7 days, so you can ask "what did we talk about yesterday?".
- **Rate answers:** 👍 and 👎 under replies, kept on your computer so bad answers can be looked at.
- **Optional:** let cloud chat know your name and the about-me facts that matter for a message (off unless you turn it on).

## 0.4.0 (October 2026)
- **Help with selected text:** mark text anywhere, right-click the character, then explain, summarise, translate or fix it.
- **Notes, to-do list and reminders**, in English and Bulgarian, kept on your computer.
- **Doing things on the PC:** open apps, folders and sites, volume, music, Windows settings, dark mode, screenshots and more.
- **The character comes alive:** petting, idle animations, reactions to downloads and the battery, break reminders and seasonal hats.
