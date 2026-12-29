# Widgets

Widgets are small live panels on the desktop: clocks, notes, weather and more. Like the folders, they lie on the desktop beneath every app. They are there while NeatWindows runs.

## Add one

1. Open the widgets page: right-click the empty desktop and choose **Add widget...**, or use the NeatWindows icon near the clock.
2. Open a group (**Time**, **Weather**, **Performance**, **Notes**, **Media**, **Apps and messages** or **Other**), or type in the search box. Click a preset. It appears in a free place, starting at the top right of the main screen.
3. Drag it where you want it.

**Sets** add several at once: Everyday, Focus, Computer and Calm.

## Always shown, or with the folders

Every widget has a **Show** choice:

- **Always:** it stays on the desktop.
- **With the folders:** it shows and hides with the folders: with the hotkey or a double-click on the empty desktop, and for the same time.

New widgets are always shown. Change it in the widget's right-click menu under **Show**, or in the settings.

## Use

| To do this | Do this |
| --- | --- |
| Move | Drag an empty part of the widget. It snaps to a fine grid. A note has a strip at the top to hold it by. |
| Change width and height | Drag the corner mark at the bottom right. Only some kinds have it. |
| Change its settings | Double-click an empty part, or right-click and choose **Settings for this widget...** On a photo frame with pictures, double-clicking only turns them, so use the right-click menu. |
| Size, background, lock, duplicate, remove | Right-click. Removing a note, list or launcher with something in it asks once more. |
| Cut, copy and paste in a note | Right-click the text |

## Kinds

| Kind | What it does | Choices |
| --- | --- | --- |
| Clock | Time and date | Digital or analog, 12 or 24 hours, seconds, date |
| World clock | Time in up to 8 cities (see below) | Cities, 12 or 24 hours |
| Date | Today in large figures | Week number |
| Calendar | A month, with arrows to other months | First day of the week, week numbers |
| Countdown | Days until a date | Title, date, every year |
| Timer | Timer, stopwatch or work timer with breaks | Kind, title, minutes, break, sound |
| Greeting | "Good morning" with your name | Name, message |
| Weather | Now, and up to 5 days ahead | City, units, forecast, details |
| System | Processor, memory, disks, battery, network speed, uptime | Which of these |
| Note | Write straight on the desktop | Paper colour, text size |
| To-do list | Add with Enter, tick off | Title |
| Launcher | Apps and files one click away. Drop them on it, from the desktop or an opened folder | Names, icon size |
| Photo frame | Pictures of a folder you choose, not of its subfolders. Click for the next | Folder, seconds, fit, shuffle |
| Media controls | Previous, play or pause, next, volume | Volume slider |
| Spotify | The song Spotify plays, its cover, previous, play or pause, next. Click the bar to jump, the cover to open Spotify | Small or large cover, progress bar |
| Discord | Unread messages and calls, only from the people you name. Click one to open Discord and take it off the widget | Application ID, people, message text |
| AI assistant | A chat with your own AI, the same one as in its window. See [below](#ai-assistant) | Text size |
| Script | Runs a script of yours and shows what it writes | Script, title, how often, text size, even-width letters |
| Text file | Shows a text file and follows its changes | File, start or end, lines, text size, even-width letters |

Every widget also has: **Show**, a name of your own, size (60 to 250 percent), background (card, solid or none), background strength, text colour, accent colour and lock.

The world clock knows: Amsterdam, Anchorage, Athens, Auckland, Bangkok, Beijing, Berlin, Bogota, Boston, Brussels, Buenos Aires, Cairo, Chicago, Copenhagen, Delhi, Denver, Dubai, Dublin, Helsinki, Hong Kong, Honolulu, Istanbul, Jakarta, Jerusalem, Johannesburg, Karachi, Kolkata, Kyiv, Lisbon, London, Los Angeles, Madrid, Melbourne, Mexico City, Miami, Moscow, Mumbai, New York, Oslo, Paris, Perth, Prague, Reykjavik, Rome, San Francisco, Sao Paulo, Seattle, Seoul, Shanghai, Singapore, Stockholm, Sydney, Tokyo, Toronto, UTC, Vancouver, Vienna, Warsaw and Washington.

## Presets

Digital clock, Big clock, Analog clock, World clocks, Today, Month calendar, Week calendar, New Year countdown, Five minute timer, Work timer, Stopwatch, Greeting, Weather now, Weather forecast, Performance, Whole computer, Network speed, Sticky note, Plain note, To-do list, Shopping list, Quick launch, Icon dock, Photo frame, Media controls, Spotify, Spotify cover, Discord, AI assistant, Script output, Log viewer, Text on the desktop.

**Your own presets:** set up a widget the way you like, then choose **Save as preset** in its settings. It appears under **Add widgets, Your presets**. What is written in a note or to-do list is not part of a preset. The apps of a launcher are.

## Your own widgets

The **Script** widget shows whatever a script of yours writes. Save this as `top.ps1`, add a **Script output** preset and choose the file:

```powershell
Get-Process | Sort-Object CPU -Descending | Select-Object -First 5 Name, CPU | Format-Table -AutoSize
```

- The file is a `.ps1`, `.bat` or `.cmd`. It runs unseen, with your rights, so choose only scripts you trust.
- It runs every 5 to 600 seconds while the widget shows, and is stopped after 20 seconds. **Run now** is in the right-click menu.
- Programs that the script starts end with it: when it finishes, when it is stopped and when NeatWindows closes. A widget script cannot leave something running.
- Up to 16,000 characters are shown.

For something that another program already writes to a file, such as a log, use the **Text file** widget.

## AI assistant

A chat with an AI of your own. Connect it once in **Settings > AI assistant**:

1. Choose the AI. **Claude Code, Codex, Gemini CLI** and **Antigravity CLI** are programs that use your own account with them: install one, then click **Sign in**. The **APIs** need a key from their website, which can cost money for each question. **Ollama** runs on your own PC. **Another API** is for any address that works like OpenAI's.
2. Choose the **chat model**, or leave it empty for the usual one.
3. Click **Test**.

Then open it as a widget, with a hotkey, from the menu of the icon by the clock, or with **Open** on that page. Except for the widget, that opens a small box: ask, and the answer comes in the same box. You choose its place, width and text size in the settings. Click the box or the answer for the whole chat. Esc closes either one. The small box also closes by itself when you go elsewhere, after you had time to read the answer. The whole chat stays open; drag it by any empty place, and resize it at its edges. **Background** in the settings makes both solid, clear or blurred.

The widget and the window show the same conversation, which lasts until **New chat** or until NeatWindows exits. Enter sends, Shift+Enter starts a new line. If you send something while it still works, it stops and does that instead. Closing the window does not stop the AI; the stop button does, together with the commands it had started.

**Full access** is off at first. The AI can then read files and look things up, but not change anything. With it on, it can run commands, download, install, update and repair things with your rights. It is told to ask before it deletes something, but an AI can make mistakes, and a web page or file that it reads can try to mislead it. Keep a backup of what matters.

**Hotkeys.** The chat and the voice each have their own. Any keys work: one key alone, Ctrl + Win, two letters, or a middle or side button of the mouse. If Windows cannot keep them for NeatWindows, the program in front gets them too, and the settings say so.

**Talking without the chat.** Press the voice keys and speak. It answers aloud, sentence by sentence while the answer still comes in, in the language you spoke. If it asks you something, it listens again; with **Keep listening** it always does.

| Press | While | Does |
| --- | --- | --- |
| Voice keys | nothing happens | Listens |
| Voice keys | it listens or writes down what you said | Stops that, and nothing is sent |
| Voice keys | it works or talks | Listens to something new, and does that instead |
| Esc twice within a second | always | Stops everything |

**The small text** shows the newest messages over other programs meanwhile, and what is heard. When you begin with something new, the last question and answer go from it; the AI still knows them, and they are in the chat. Clicks go through it. You choose its place, width, text size, background, how many messages, and how long it stays, or turn it off. If a game in full screen hides that monitor, the text, the glow and the small box use another one, if you have it. While it listens, a glow lies around the screen, and a violet one while it talks. That can be turned off too.

**Voices.** Choose one of Windows, or download ten natural ones (154 MB, once). They are the free [Supertonic 3](https://github.com/supertone-inc/supertonic), run on your PC, and speak English, Arabic, Bulgarian, Croatian, Czech, Danish, Dutch, Estonian, Finnish, French, German, Greek, Hindi, Hungarian, Indonesian, Italian, Japanese, Korean, Latvian, Lithuanian, Polish, Portuguese, Romanian, Russian, Slovak, Slovenian, Spanish, Swedish, Turkish, Ukrainian and Vietnamese. For other languages a voice of Windows is used. They need about 350 MB of memory while you talk, and let go of it three minutes later.

**Norwegian voices** are chosen apart, because the ten above do not speak it. While Norwegian is chosen under **What you say**, the settings show only these. Windows has one. There are two downloads with more:

| Download | Voices | Needs |
| --- | --- | --- |
| **Norwegian voices** (1187 MB) | Four women and four men, by the free [Chatterbox](https://huggingface.co/ResembleAI/chatterbox) | A graphics card with about 3 GB of free memory. The first word takes a few seconds, on an older card longer |
| **Small Norwegian voices** (152 MB) | Two men, by the free [Piper](https://github.com/rhasspy/piper). Its part that knows how words sound, eSpeak NG, has the GPL licence | Nothing: they answer at once on any PC |

If the graphics card has no room or is too slow, for example because of a game, a small voice reads the answer, or the one of Windows. The voices of Chatterbox are no real people: another program made them up from a description. They now and then say a word wrong, most often an English name.

**Listening** is done by Windows at first: turn on online speech recognition in its privacy settings for the best result. Which languages work depends on the speech languages installed in Windows.

**English and Norwegian** are understood much better without Windows. Under **What you say**, download the one that you speak:

| Download | What it is |
| --- | --- |
| **English** (829 MB, or 765 MB if you have the other) | [Whisper](https://github.com/openai/whisper) large turbo by OpenAI, and a smaller one for PCs without a good graphics card |
| **Norwegian** (604 MB, or 540 MB if you have the other) | [Whisper as the National Library of Norway trained it](https://huggingface.co/NbAiLab/nb-whisper-medium) |

They run on your PC, so the sound is not sent anywhere. After you stop talking the words are there in less than a second with a good graphics card, and in a few seconds without one. The very first time can take half a minute. It listens for the language that you chose: with Norwegian chosen, English is written down in Norwegian. Names are written as they sound, which your AI is told. A video that plays in the room does no harm if it is clearly quieter than you. It needs about 1 GB of memory while you talk, and lets go of it three minutes later.

In the chat, what you say is written in the box and waits for Enter, unless **Send what I say** is on.

**How it answers** is in a text file, [AGENTS.md](assistant/AGENTS.md): short, simple things at once, and what it has to ask first. **Edit** in the settings makes your own copy of it, **Standard** goes back. **Thinking** set to **Quick** gives answers sooner.

## What leaves your PC

The weather widget and the quick panel send the city name to open-meteo.com, every 15 minutes at most, or every 2 minutes after a failure. The Discord widget uses the internet to sign in, and a script of yours may use it too. The AI assistant sends what you ask, and what it reads to answer, to the AI you chose. What NeatWindows itself uses it for is in the [README](README.md#what-it-does-to-your-pc).

The Spotify widget asks Windows what Spotify is playing. It needs no sign-in and sends nothing. It reads the Spotify app, not Spotify in a web browser, and needs Windows 10 version 1809 or later.

The Discord widget talks to the Discord app on this PC, so it also works with Do Not Disturb on and with notifications off. Set it up once. The easy way: in the widget's settings choose **Start guide**, which shows a picture of every click and checks what you paste. By hand, with an application of your own:

1. At https://discord.com/developers/applications, make a **New Application**. Under **OAuth2**, add the redirect `http://localhost`, turn on **Public Client** and save.
2. Put its **Application ID** in the widget's settings.
3. In the Discord app, open **User Settings** (the cogwheel), choose **Developer** and turn on **Developer Mode**. Then right-click a message in a person's DM and choose **Copy Message Link**. Under **People**, click **Paste**, give a name if you like and click **Add**. Names can be changed in the list later. Everyone you add stays in **Your library** under the list, so somebody you removed is added again with one click. The cross beside a name takes it out of the library.
4. Click **Sign in** on the widget and approve in Discord.

It counts what arrives while NeatWindows runs: Discord does not say what was already unread, or what you read in Discord. A count goes away when you click the row, reply, or join the call. Discord allows up to 10 channels for an application like this. The sign-in is saved encrypted in `%LOCALAPPDATA%\NeatWindows\discord.token`; delete that file to sign out. Messages are not saved.

## Good to know

- The launcher only points to files. It never moves or hides them.
- A timer keeps going while hidden, and after a restart of NeatWindows. It cannot ring while NeatWindows is closed; it rings at the next start.
- What you write in notes and to-do lists is saved in `config.json`, unencrypted. The copies in `backups`, made at the first start of a day, hold it too. A note takes up to 20,000 characters.
- Going back to earlier settings also takes the widgets and your presets back to that day. What you have now is kept as "Before you last went back", and the one before that as well.
- Removing a widget deletes what is written in it.

## In `config.json`

Each entry of `widgets` has:

| Name | Meaning | Default |
| --- | --- | --- |
| `id` | Any text, different for each widget | made for you |
| `kind` | `clock`, `worldclock`, `date`, `calendar`, `countdown`, `timer`, `greeting`, `weather`, `system`, `note`, `todo`, `launcher`, `photos`, `media`, `spotify`, `discord`, `assistant`, `script` or `textfile` | |
| `x`, `y` | Place on the desktop | |
| `width`, `height` | Of a widget you resized, else 0 | 0 |
| `show` | `always` or `folders` | `always` |
| `scale` | Percent, 60 to 250 | 100 |
| `back` | `card`, `solid` or `none` | `card` |
| `opacity` | Of a card, 0 to 100 | 90 |
| `color` | Accent `#RRGGBB`, or null for the general one | null |
| `ink` | Text: `auto`, `white` or `black` | `auto` |
| `locked` | Cannot be dragged or resized | false |
| `name` | Your own name for it | null |
| `options` | The choices of its kind, all as text | |

`presets` holds your own presets, in the same form.

A kind that this version does not know is left in the file and not shown.

## For developers: adding a kind

1. Write a class in `WidgetViews.cs` that extends `WidgetView`. `Build` makes the content, and `Tick` is called once a second while it shows. Keep everything that must last in the widget's options, because the view is made again after every change.
2. Add a `WidgetKind` to `WidgetCatalog.Kinds`, with its `Category`, its size and its `WidgetSetting` list. The settings page is made from that list.
3. Add a `Preset` or two.

Rules: draw with the colours of the `WidgetContext`, do slow work (disk, network) away from the window thread, and check `C.Preview` before doing anything that acts, because the settings page builds a view for its picture.
