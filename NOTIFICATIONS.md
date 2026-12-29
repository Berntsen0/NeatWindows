# Neat notifications

Small dots just under the top right corner of every screen (choose which under **Screens**), over all windows, in place of notification banners. Hover to see what a dot is about. Click it to go there and take it away. Turn it on and off under **Settings, Notifications**, where **Show examples** shows every dot.

| Dot | Means | Goes away when you |
| --- | --- | --- |
| Green, pulsing | Someone is calling on Discord | click it, switch to Discord, or the call ends |
| Red with a number | Discord messages | click it, go to Discord, or reply. None shows for messages while Discord is in front |
| Pulsing amber, C or Co | Claude or Codex needs your answer | click it or answer |
| Blue, C or Co | Claude or Codex has finished | click it, switch to the editor, or send the next prompt |
| Grey with a number | Notifications from other programs | click it for the list, then click an entry, its × or **Clear all**; or clear them in the action centre |

**Notifications cannot be shown over exclusive fullscreen.** A game in that mode covers the dots on its own screen; the other screens still show them. Borderless full screen should not cover them.

## The list behind the grey dot

Clicking the grey dot opens the notifications under it. Clicking one brings up the program that sent it, or starts it. Windows does not say which page or message it was about, so it cannot go straight there. The list closes when you click the dot again, or 12 seconds after the mouse leaves it.

## Sounds

Each kind has its own tune and volume. Under **Sounds**, pick from 14 tunes and set the volume from 0 (silent) to 100 %. A tune plays when a dot comes or its number grows. The same one is not played again for 10 seconds (3 to 60 under **Sounds**), and when several come at once only the most important plays. Discord and other programs may still play their own sounds.

## Discord

Works with Do Not Disturb on, because it asks the Discord app itself, with your own application. See the Discord widget in [WIDGETS.md](WIDGETS.md) for how to set one up. The application ID is taken from that widget until you change it on the Notifications page. The people are shared with the widget: a change in one place changes both. To have other people for the dots, click **Separate list**; remove everyone from it to share again.

Only direct messages listed under **People** show, at most ten. Whoever you added before is in **Your library** there, to swap people with one click. Discord gives no way to listen to all of them.

## Claude Code

Claude Code reports through hooks in `%USERPROFILE%\.claude\settings.json`. Each runs `NeatWindows.exe` with the arguments `--agent claude`, for the events `Stop`, `PermissionRequest`, `Notification` (permission and input), `PreToolUse` (questions and plans), `PostToolUse`, `UserPromptSubmit` and `SessionEnd`. If the program is moved, change the path there.

## Codex

NeatWindows reads the logs in `%USERPROFILE%\.codex\sessions`. Nothing in Codex needs to be set up. Codex does not log its requests for approval, so those give no dot; its questions do.

## Windows' notification sounds

**Turn off Windows notification sounds** (under **Sounds**, off at first) silences the notifications of all programs, also while the dots are off. It is the same as **Allow notifications to play sounds** in Windows' own settings, and needs no administrator. The old value is kept in `config.json` and put back when the setting is turned off or NeatWindows exits. The tunes of the dots are still heard, and so are sounds that a program plays itself, such as Discord's, and other sounds of Windows, such as the one for an error.

## Windows' banners

With **Hide Windows' banners** on, `ShowBanner` is set to 0 for each program under `HKCU\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings`. The old values are kept in `config.json` and put back when the setting is turned off or NeatWindows exits. A program that sends its very first notification may still show one banner.

## What is stored and sent

Nothing is sent anywhere except to Discord's own app and sign-in. For Claude and Codex only the session, the state and the folder name are kept. Message texts are not saved.
