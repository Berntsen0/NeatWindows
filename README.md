# NeatWindows

NeatWindows tidies the Windows desktop. It puts your desktop icons in folders that stay out of sight until you ask for them.

- **Folders** that appear when you hold a hotkey or double-click the empty desktop. Drop icons on a folder to put them away, and drag them out to take them back.
- **Search:** while the folders show, just type. It finds what is in any folder, and your installed apps. Start with `!` to search almost all files on the PC: `!invoice`. `!e:\ invoice` looks on one drive or in one folder, and `!invoice\` finds only folders.
- **Widgets:** clocks, notes, weather, system load, Spotify, Discord and more. See [WIDGETS.md](WIDGETS.md).
- **An AI assistant**, if you connect one of your own: Claude Code, Codex, Gemini CLI, Antigravity CLI, or an API with your key. A chat as a widget or on a hotkey, and another hotkey to talk with it over any program, with natural voices if you want them, also in Norwegian. See [WIDGETS.md](WIDGETS.md#ai-assistant).
- **A clear or blurred taskbar**, and a Start menu of its own if you want one.
- **Small dots** instead of notification banners. See [NOTIFICATIONS.md](NOTIFICATIONS.md).

## Install

1. Download the installer for your Windows from the [newest release](https://github.com/Berntsen0/NeatWindows/releases/latest): `NeatWindows-Setup-Windows10.exe` or `NeatWindows-Setup-Windows11.exe`.
2. Open it. It installs for you only and needs no administrator rights.

The installer is not signed with a certificate that Windows knows, so Windows may say "Windows protected your PC". Click **More info**, then **Run anyway**. If Smart App Control is on in Windows 11, it may block NeatWindows without giving you that choice.

NeatWindows looks for a new version once a day and asks before installing it. To remove it, use **Settings > Apps** in Windows. The files it hid then show on the desktop again.

Tested on Windows 10 22H2 and, in a virtual machine, on Windows 11 26H2. Not tested on ARM.

## What it does to your PC

Some of what NeatWindows does is also what harmful programs do, so here is what, why and where to read it.

| What | Why | Code |
| --- | --- | --- |
| Hides files on your desktop (the ordinary "Hidden" setting) | So that icons in a folder leave the desktop. They are not moved. **Settings > About > Restore all desktop icons** shows them again | [DesktopFiles.cs](DesktopFiles.cs) |
| Listens to the mouse | Right-click and double-click on the empty desktop | [Desktop.cs](Desktop.cs) |
| Checks many times a second whether the hotkey is held, and whether another key is held with it | To show the folders, but not when the keys are part of another shortcut | [Hotkey.cs](Hotkey.cs), [NeatWindows.cs](NeatWindows.cs) |
| Listens to the keyboard while its own Start menu or the keyboard layout lock is on | The Windows key opens the menu; Win+Space is blocked by the lock | [StartKeys.cs](StartKeys.cs), [KeyboardLock.cs](KeyboardLock.cs) |
| Listens to the keyboard while the folders show | What you type at the empty desktop goes to the search. Keys for any other window are passed on untouched. **Settings > General > Type to search** turns it off | [Search.cs](Search.cs) |
| Reads the names of the files on your drives, only when you start a search with `!` | To find any file. The names stay in memory, are forgotten five minutes after the last such search, and are not saved or sent | [FileIndex.cs](FileIndex.cs) |
| Windows 11: loads a small DLL into Explorer, only while a clear or blurred taskbar is chosen | The taskbar is drawn inside Explorer, and there is no way to change it from outside | [win11/explorer](win11/explorer), [ExplorerTaskbar.cs](win11/ExplorerTaskbar.cs) |
| Uses a little memory inside Explorer, on Windows 10 too | To ask Explorer whether there is an icon under the mouse. No code of ours runs there for this | [Desktop.cs](Desktop.cs) |
| Takes a picture of the screen when it shows a blurred or glass background | To draw the blur. They stay in memory and are not saved or sent | [FolderView.cs](FolderView.cs), [Glass.cs](Glass.cs) |
| Reads Codex's session logs, and is told by Claude Code's hooks if you add them, only while the dots are on | To show when they finish or wait for you | [AgentSignals.cs](AgentSignals.cs) |
| Reads other programs' notifications and turns off their banners, only while the dots are on | To show dots instead. The banners come back when it exits | [WindowsNotes.cs](WindowsNotes.cs) |
| Turns off the sounds of Windows notifications, only if you turn that on | For a quiet PC. The sounds come back when it exits | [WindowsNotes.cs](WindowsNotes.cs) |
| If you run it as administrator: starts itself again with the ordinary rights that Explorer has | Windows does not let you drop icons on a program that has more rights than Explorer | [Rights.cs](Rights.cs) |
| Asks for administrator rights when you put an icon from the desktop of all users in a folder, take it out or delete it | Only an administrator can hide or show those. If you say no, the icon stays as it is | [DesktopFiles.cs](DesktopFiles.cs) |
| Reads the company name in a program, and Windows' own list of games | To suggest a name such as "Games" for a new folder | [Naming.cs](Naming.cs) |
| Runs the AI program you connected, unseen, when you ask it something. With **Full access** on, the AI runs commands, downloads, installs and changes files with your rights, without a question from Windows or NeatWindows each time | It is the point of the AI assistant. Full access is off until you turn it on in **Settings > AI assistant**, and without it the AI can only read files and look things up | [AssistantPrograms.cs](AssistantPrograms.cs), [AssistantApi.cs](AssistantApi.cs) |
| Registers the hotkeys of the AI assistant with Windows, or looks whether those keys are down, and uses the microphone after you press them or the microphone button | To open the chat and write down what you say. It stops when you stop talking, and no sound is kept. If you turn on **Keep listening**, or if the AI asks something, it listens again after the answer. The screen glows at the edges meanwhile | [Assistant.cs](Assistant.cs), [Speech.cs](Speech.cs), [Microphone.cs](Microphone.cs), [Talk.cs](Talk.cs) |
| Runs a second, unseen copy of itself while the assistant talks with a natural voice, and another while it listens in English or Norwegian. With a small Norwegian voice it runs Piper (`piper.exe`) instead | They load the engines for that, which are not ours. If one breaks, your folders go on | [Packs.cs](Packs.cs), [Voices.cs](Voices.cs), [NorwegianVoices.cs](NorwegianVoices.cs), [SpeakerEngine.cs](SpeakerEngine.cs), [SpeechEngine.cs](SpeechEngine.cs) |
| Runs scripts that you put in a script widget | You choose the script, and it runs with your rights | [WidgetViews.cs](WidgetViews.cs) |

Keys you press in other programs are not recorded. Your settings, the names of the files in your folders, and what you write in notes and lists are kept unencrypted in `config.json` beside the program, with copies in `backups`. None of it is sent, unless you or the AI assistant include it in a question to your AI. Keys for an AI are kept encrypted for your Windows account in `%LOCALAPPDATA%\NeatWindows\ai.keys`.

NeatWindows uses the internet for this only:

- GitHub (`api.github.com`), once a day, to look for a new version. When you say so, it is downloaded from GitHub too. You can turn that off.
- `open-meteo.com`, for the weather, if you fill in a city.
- `discord.com`, to sign in, if you set up Discord.
- The AI you connected, only when you use the assistant. What you write goes there, and so does what the AI reads on this PC to answer you: files, web pages and what commands say. With an API NeatWindows sends it itself; Claude Code and the other programs do it their own way.
- Web pages that an AI you connected as an API asks to read. Claude Code and the other programs open theirs themselves.
- `huggingface.co`, and `nuget.org`, `github.com` or `files.pythonhosted.org`, once, if you download voices or the English or Norwegian speech recognition. Each file has to be exactly the one this version was tried with.
- Microsoft, when you speak to the assistant and online speech recognition is on in Windows. If it is off, or if you chose English or Norwegian in the settings, the words are recognised on this PC.

Updates only install if they are signed with the developer's key. See [Updates.cs](Updates.cs).

## Build it yourself

You need nothing but Windows: the compilers that come with it are enough.

```powershell
.\build.ps1          # NeatWindows.exe, for the Windows you are on
.\build-setup.ps1    # both installers
```

The code is C# 5 with WPF. The tests are PowerShell scripts in `experiments`. They use the real mouse and desktop, so leave the PC alone while they run.

## Licence

[MIT](LICENSE)
