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
| Script | Runs a script of yours and shows what it writes | Script, title, how often, text size, even-width letters |
| Text file | Shows a text file and follows its changes | File, start or end, lines, text size, even-width letters |

Every widget also has: **Show**, a name of your own, size (60 to 250 percent), background (card, solid or none), background strength, text colour, accent colour and lock.

The world clock knows: Amsterdam, Anchorage, Athens, Auckland, Bangkok, Beijing, Berlin, Bogota, Boston, Brussels, Buenos Aires, Cairo, Chicago, Copenhagen, Delhi, Denver, Dubai, Dublin, Helsinki, Hong Kong, Honolulu, Istanbul, Jakarta, Jerusalem, Johannesburg, Karachi, Kolkata, Kyiv, Lisbon, London, Los Angeles, Madrid, Melbourne, Mexico City, Miami, Moscow, Mumbai, New York, Oslo, Paris, Perth, Prague, Reykjavik, Rome, San Francisco, Sao Paulo, Seattle, Seoul, Shanghai, Singapore, Stockholm, Sydney, Tokyo, Toronto, UTC, Vancouver, Vienna, Warsaw and Washington.

## Presets

Digital clock, Big clock, Analog clock, World clocks, Today, Month calendar, Week calendar, New Year countdown, Five minute timer, Work timer, Stopwatch, Greeting, Weather now, Weather forecast, Performance, Whole computer, Network speed, Sticky note, Plain note, To-do list, Shopping list, Quick launch, Icon dock, Photo frame, Media controls, Spotify, Spotify cover, Discord, Script output, Log viewer, Text on the desktop.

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

## What leaves your PC

The weather widget and the quick panel send the city name to open-meteo.com, every 15 minutes at most, or every 2 minutes after a failure. The Discord widget uses the internet to sign in, and a script of yours may use it too. What NeatWindows itself uses it for is in the [README](README.md#what-it-does-to-your-pc).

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
| `kind` | `clock`, `worldclock`, `date`, `calendar`, `countdown`, `timer`, `greeting`, `weather`, `system`, `note`, `todo`, `launcher`, `photos`, `media`, `spotify`, `discord`, `script` or `textfile` | |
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
