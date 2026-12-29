# NeatWindows

A Windows desktop program: folders for desktop icons that stay hidden until a hotkey is held, widgets, its own Start menu, a clear taskbar and notification dots. C# 5 and WPF on .NET Framework 4, built with the compiler that comes with Windows. What users see is described in `README.md`, `WIDGETS.md` and `NOTIFICATIONS.md`.

This file is for every AI tool. `CLAUDE.md` only loads it, so change this one.

**The repository is public.** No personal details, passwords or names of test users in code, comments, scripts, pictures or commits.

**`NeatWindows.exe` and `config.json` in this folder are the user's own running copy, with their real icons.** Always build with `-out`. Never edit that `config.json`: it is the only record of which files are hidden.

## Commands

| To | Run in this folder |
| --- | --- |
| Compile (1 s) | `.\build.ps1 -out experiments\NeatWindows-test.exe`, for Windows 11 add `-windows 11` |
| Build and test | `.\experiments\test.ps1 regress use`. `-vm` runs them in the Windows 11 VM, `-list` shows all tests |
| See what each file is for | `head -n 2 *.cs win1?/*.cs` (bash). Every file starts with it |
| See the parts of a file | `grep -n -e '// ---- ' -e '^    [a-z ]*class ' FolderView.cs` |
| Give the user the new version | `.\experiments\update-live.ps1`, when it is finished and tested |

"Running scripts is disabled", as from bash: `powershell -ExecutionPolicy Bypass -File experiments/test.ps1 regress use`.

## Rules that are easy to break

- Only C# 5: no `?.`, `$""`, `nameof`, `out var`, `=>` members or property initialisers.
- `Config.Save` writes every general setting by name. A new one that is not added there is lost.
- `Config` is replaced when the file is edited. Read it through `Controller.Config` each time, never keep it.
- A file that cannot be reached is not gone. Only drop a hidden file from the settings when its folder can be read and the file is not in it.
- Never allow the Move effect for a drop from Explorer: it then deletes the user's file. Desktop files are hidden, never moved.
- A window on the desktop must be pinned with `DesktopLayer.Pin`, or it covers apps.
- A new window gets no title, or one that starts with `NeatWindows `. The tests take any other tool window for the opened folder.
- A window that takes the keyboard (`Native.TakeKeyboard`) also needs `Native.WhenLeft`, or it can stay open after Alt+Tab. If it starts something and closes, call `DesktopLayer.GiveBack` first, or that can stay behind a notification.
- A mouse hook and Explorer's icon list count in real pixels, everything else in the scaling of the main monitor. Convert with `DesktopView.FromReal` and `ToList`, or clicks miss on a monitor with another scaling.
- A window by the taskbar takes its place from `Taskbar.Room`. Windows does not leave a taskbar that hides itself out of the work area, so it would be covered.
- Give every new `DispatcherTimer` the priority `DispatcherPriority.Normal`. The default one can come seconds late.
- The window thread shows the folders and runs the animations, so it must never wait. Web requests and Windows' slow lists go on another thread.
- A file can be on a server that is off, and then every question about it takes 20 seconds or more. Ask `Network.Away` first, look at it in `Network.Do`, and start it with `Network.Start`.
- `assistant\AGENTS.md` is not for work on this repository: it is what NeatWindows tells the user's AI. It is built into the program.
- What differs between Windows 10 and 11 goes in `win10\Platform.cs` and `win11\Platform.cs`, with the same members in both.

## Test as much as the change needs

- **Small change:** build for both Windows versions, and run only the checks it can affect.
- **Windows 11, administrator rights or the installer:** also test in the VM, with the rights and settings of a real PC. UAC is off on the main PC, so rights problems never show there.
- **Release:** run the full set, on Windows 10 and in the VM.
- Run one script at a time on a desktop, because they share the mouse. The main PC and the VM can work at the same time.
- A failed check names the window that was in front. If that is not the desktop or the test copy, look there first.
- Wait for a sign that something happened, not for a fixed time. Before a check that something did *not* happen, keep a wait.
- Say in the reply which tests were left out. `SKIPPED` means not tested.

| Changed | Tests |
| --- | --- |
| Hiding files, `config.json`, shortcuts | `regress` |
| Opened or closed folders, icons | `use layer` |
| Right-click menus | `layer:menu grid` |
| The bare desktop, window order, hotkey | `layer grid doubleclick` |
| Dropping icons | `end-to-end` |
| Places on the screen, mouse hooks, monitors | `monitors -vm` |
| `Network.cs`, `Icons.cs`, starting files | `network use` |
| Settings window, looks | `settings` |
| Start menu | `start` |
| Search, `FileIndex.cs` | `search start` |
| Widgets | `widgets:cases` and the part that fits: `show`, `content`, `follow`, `bad`, `gallery`, `sets` |
| Taskbar, `win11\` | `taskbar -vm` |
| `Assistant*.cs`, `Speech*.cs`, `Microphone.cs`, `Packs.cs`, `Voice*.cs`, `NorwegianVoices.cs`, `SpeakerEngine.cs`, `Talk.cs`, `SettingsAssistant.cs` | `assistant`, here and with `-vm`: only the VM listens and talks. Parts: `page`, `chat`, `programs`, `api`, `keys`, `widget`, `voice` (downloads 306 MB), `talk`, `norwegian` (also English; downloads 1.4 GB). The large Norwegian voices need a graphics card, so the VM only tests that a small one takes over |
| `Notifications.cs`, `AgentSignals.cs` | `dots`. `-vm` also tests the dot of Claude Code |
| `WindowsNotes.cs` | `banners dots -vm` |
| `QuickPanel.cs`, `KeyboardLock.cs` | `panel panel:lock -vm` |
| `PanelIcon`, the icons by the clock and their menu | `panel:icon` here and with `-vm`: Windows 10 and 11 differ |
| `Updates.cs`, `Install.cs`, `setup\` | `updates`, prepared as its first lines say |
| `Rights.cs`, icons for all users | `rights ask -vm` |

## Notes in the vault

The project's folder is `E:\Obsidian\Vault\NeatWindows`. Read only what the task needs:

- A test fails: `Knowledge\NeatWindows failed tests.md`, then `Knowledge\NeatWindows running the tests.md`.
- Mouse, focus or window order: `Knowledge\NeatWindows desktop mouse and window traps.md`.
- Why something works the way it does: `Design\NeatWindows folders and views.md`.
- What is known to be missing: `Bugs\NeatWindows known limitations.md`. Ideas: `Ideas\NeatWindows ideas to try.md`.
- Releasing: `Projects\NeatWindows release and update plan.md`. Publish only when the user asks.
- What was done last: `git log`, and the newest note in `Log\`.

### Keep "NeatWindows interactions" up to date

`E:\Obsidian\Vault\NeatWindows\NeatWindows interactions.md` lists everything the program reads or changes outside itself, and how: files, Explorer, hooks, registry, system calls, other programs, network.

Whenever you add, change or remove such an interaction, update that note in the same session, without asking, and say that you did. This applies whether or not the session is logged. If users should know about it, update the table in `README.md` too.

### Write down every failed test

Each time a test fails, add it to `E:\Obsidian\Vault\NeatWindows\Knowledge\NeatWindows failed tests.md` in the same session, without asking, also when the test was at fault and not the program. Give the date, the script and check, the build and the PC or VM, why it failed, how it was fixed, and how the fix was checked. If the cause is not known, write that.
