# The AI assistant with pretend programs and a pretend server: its window, settings page, hotkey, answers, steps, errors,
# stopping, going on with a conversation, and full access. No real AI is asked and nothing is sent to the internet.
# -part runs only some of it: small (the box that the chat opens as), page (the settings), chat (Claude Code), programs (the others), api, keys, widget, voice, talk and norwegian (only in the VM; voice downloads the natural and the small Norwegian voices, 306 MB, and norwegian the speech recognition of Norwegian and English, 1.4 GB). They do not need each other.
param([string]$part = 'all')
$parts = 'small', 'page', 'chat', 'programs', 'api', 'keys', 'widget', 'voice', 'talk', 'norwegian'
$wanted = if ($part -eq 'all') { $parts } else { @($part -split '[, ]+' | Where-Object { $_ }) }
foreach ($p in $wanted) { if ($p -notin $parts) { "unknown part '$p'; use: $($parts -join ', ')"; exit 1 } }
$ErrorActionPreference = 'Stop'; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class In {
  [StructLayout(LayoutKind.Sequential)] public struct RC { public int L, T, R, B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RC r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte s, uint f, IntPtr e);
  [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, uint d, IntPtr e);
  // Only if this window is under it: a click must never land in something of the user.
  public static bool Click(IntPtr h, int x, int y) {
    if (WindowFromPoint(new PT { X = x, Y = y }) != h) return false;
    SetCursorPos(x, y); System.Threading.Thread.Sleep(40); mouse_event(2, 0, 0, 0, IntPtr.Zero); mouse_event(4, 0, 0, 0, IntPtr.Zero); return true; }
  public static RC Rect(IntPtr h) { RC r; GetWindowRect(h, out r); return r; }
}
"@
[In]::SetProcessDPIAware() | Out-Null
if (-not (Wait-Idle 5 25)) { 'SKIPPED: the PC is in use'; exit 2 }
$exe = "$PSScriptRoot\NeatWindows-test.exe"; $work = Join-Path $env:TEMP 'neatwindows-assistant'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$work = (New-Item -ItemType Directory $work).FullName; $cfg = "$work\config.json"
$script:failed = 0
function WaitFor($test, $ms = 8000) { $t = [Diagnostics.Stopwatch]::StartNew(); do { try { $ok = & $test } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 80 } } while (-not $ok -and $t.ElapsedMilliseconds -lt $ms); [bool]$ok }
function Check($what, $test) { $ok = WaitFor $test; if (-not $ok) { $script:failed++; $what += "  [in front: $([Desk]::Front())]" }; "{0}  {1}" -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what }
$A = [Windows.Automation.AutomationElement]; $all = [Windows.Automation.TreeScope]::Descendants; $P = [Windows.Automation.PropertyCondition]
function Window($title = 'NeatWindows assistant') { $A::RootElement.FindFirst('Children', (New-Object Windows.Automation.AndCondition (New-Object $P $A::ProcessIdProperty, $app.Id), (New-Object $P $A::NameProperty, $title))) }
function Named($name, $in = (Window), $type) { $c = New-Object $P $A::NameProperty, $name; if ($type) { $c = New-Object Windows.Automation.AndCondition $c, (New-Object $P $A::ControlTypeProperty, ([Windows.Automation.ControlType]::$type)) }; $e = $in.FindFirst($all, $c); if (-not $e) { throw "no control '$name'" }; $e }
function Press($name, $in = (Window)) { (Named $name $in Button).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep -Milliseconds 150 }
function Texts($name) { @((Window).FindAll($all, (New-Object $P $A::NameProperty, $name)) | ForEach-Object { $_.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value }) }
function Put($text) { (Named 'Ask the assistant' (Window) Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text) }
function Ask($text) { Put $text; Press 'Send' }
function Ready { [bool](Named 'Send' (Window) Button) }
function Key($vk, $up) { [In]::keybd_event($vk, 0, $(if ($up) { 2 } else { 0 }), [IntPtr]::Zero); Start-Sleep -Milliseconds 30 }
function Shot($n, $title = 'NeatWindows assistant') { Start-Sleep -Milliseconds 250; $h = [IntPtr](Window $title).Current.NativeWindowHandle; $r = [In]::Rect($h); $b = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [In]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $b.Save("$work\$n.png"); $g.Dispose(); $b.Dispose() }
# The settings, changed in the file as a user could. The program reads them within a second or so.
function Configure($change) { $c = [IO.File]::ReadAllText($cfg) | ConvertFrom-Json; & $change $c; [IO.File]::WriteAllText($cfg, ($c | ConvertTo-Json -Depth 8)) }
function Need($full) { if ((Head).Contains('Full access') -ne $full) { Configure { param($c) $c.assistant.fullAccess = $full }; if (-not (WaitFor { (Head).Contains('Full access') -eq $full })) { throw "full access did not change: $(Head)" } } }
# Not without need: once the program has read the file again the chat is a new one, and no longer listens.
function Provider($id, $name) { if ((Config).assistant.provider -eq $id -and (Head) -like "$name*") { return }; Configure { param($c) $c.assistant.provider = $id }; if (-not (WaitFor { (Head) -like "$name*" })) { throw "the settings were not read: $(Head)" } }
# Talking without the chat: its small window, and all that it showed until something happened.
function Small { $w = Window 'NeatWindows captions'; if ($w) { @($w.FindAll($all, [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name -replace '\s*\n\s*', ' ' }) -join ' / ' } }
function Watch($until, $ms = 25000) { $script:seen = @(); $t = [Diagnostics.Stopwatch]::StartNew(); do { $now = Small; if ($now -and $now -notin $seen) { $script:seen += $now }; Start-Sleep -Milliseconds 40 } while ($t.ElapsedMilliseconds -lt $ms -and -not (& $until)); "      it showed: $($seen -join ' // ')" }
function Voice-Key { Key 0x84; Key 0x84 $true }
function Told { if (Test-Path "$work\claude.said") { ((Said-To claude) -split "`n")[0] } }
# The chat opens as a small box, and a click on that makes it the whole chat. Only that has the line with the model.
function Whole { $w = Window; if ($w) { [bool]$w.FindFirst($all, (New-Object $P $A::AutomationIdProperty, 'assistant model')) } }
function Click-Box { $b = (Named 'Ask the assistant' (Window) Edit).Current.BoundingRectangle; [In]::Click([IntPtr](Window).Current.NativeWindowHandle, [int]($b.X + $b.Width / 2), [int]($b.Y + $b.Height / 2)) | Out-Null }
function Open-Small { if (-not (Window)) { Start-Process $exe -ArgumentList "`"$cfg`" --assistant" -Wait; WaitFor { Window } | Out-Null } }
function Open-Chat { Open-Small; if (-not (Whole)) { Start-Sleep -Milliseconds 700; Click-Box; if (-not (WaitFor { Whole })) { throw "a click does not open the whole chat  [in front: $([Desk]::Front())]" } } }
function Close-Chat { (Window).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close(); WaitFor { -not (Window) } | Out-Null }
# What the small box shows under or above what is typed.
function Shown($kind) { @((Window).FindAll($all, (New-Object $P $A::AutomationIdProperty, "captions $kind")) | Where-Object { -not $_.Current.IsOffscreen } | ForEach-Object { $_.Current.Name }) }
function Head { (Window).FindFirst($all, (New-Object $P $A::AutomationIdProperty, 'assistant model')).Current.Name }

# ---- One pretend program for all four. It keeps what it was given, and answers by what was said.
$aao = [string][char]0xE5 + [char]0xF8 + [char]0x20AC   # letters that go wrong when an encoding does
@'
param($kind)
$in = New-Object IO.MemoryStream; [Console]::OpenStandardInput().CopyTo($in); $said = [Text.Encoding]::UTF8.GetString($in.ToArray())
[IO.File]::WriteAllText("$PSScriptRoot\$kind.said", $said)
$out = [Console]::OpenStandardOutput()
function Say($o) { $b = [Text.Encoding]::UTF8.GetBytes(($o | ConvertTo-Json -Depth 8 -Compress) + "`n"); $out.Write($b, 0, $b.Length); $out.Flush() }
$id = "session-$kind-1"; $nice = 'Hei ' + [char]0xE5 + [char]0xF8 + [char]0x20AC
if ($said -match 'BROKEN') { [Console]::Error.WriteLine('it broke on purpose'); exit 3 }
switch ($kind) {
  'claude' {
    # What it was told in a file, which is gone after the answer.
    if ([IO.File]::ReadAllText("$PSScriptRoot\claude.args") -match '--append-system-prompt-file "([^"]+)"') { Copy-Item -LiteralPath $Matches[1] "$PSScriptRoot\claude.about" -Force }
    Say @{ type='system'; subtype='init'; session_id=$id; model='pretend-claude' }
    if ($said -match 'SLOW|BRIEF') { Say @{ type='stream_event'; event=@{ type='content_block_start'; content_block=@{ type='text' } } }; Say @{ type='stream_event'; event=@{ type='content_block_delta'; delta=@{ type='text_delta'; text='I will look at that first. It takes a moment.' } } } }
    if ($said -match 'BRIEF') { Start-Sleep 6; Set-Content "$PSScriptRoot\brief.done" 1 }
    if ($said -match 'SLOW') { Say @{ type='assistant'; message=@{ content=@(@{ type='tool_use'; name='Bash'; input=@{ command='wait' } }) } }; Set-Content "$PSScriptRoot\slow.pid" $PID; Start-Sleep 60 }
    if ($said -match 'REFUSED') { Say @{ type='result'; subtype='success'; is_error=$true; result='Not logged in'; session_id=$id }; exit 1 }
    Say @{ type='stream_event'; event=@{ type='content_block_start'; content_block=@{ type='text' } } }
    foreach ($w in 'Hei ', $nice.Substring(4)) { Say @{ type='stream_event'; event=@{ type='content_block_delta'; delta=@{ type='text_delta'; text=$w } } } }
    Say @{ type='assistant'; message=@{ content=@(@{ type='text'; text=$nice }, @{ type='tool_use'; name='Bash'; input=@{ command="echo  one`ntwo" } }) } }
    Say @{ type='stream_event'; event=@{ type='content_block_start'; content_block=@{ type='text' } } }
    Say @{ type='stream_event'; event=@{ type='content_block_delta'; delta=@{ type='text_delta'; text=$(if ($said -match 'ASKS') { 'Shall I?' } else { 'Done.' }) } } }
    Say @{ type='result'; subtype='success'; is_error=$false; result='Done.'; session_id=$id }
    # Something it opened for the user holds on to its output and goes on.
    if ($said -match 'OPENS') { $p = Start-Process ping.exe '-n 25 127.0.0.1' -NoNewWindow -PassThru; Set-Content "$PSScriptRoot\opened.pid" $p.Id; Start-Sleep 60 }
  }
  'codex' {
    Say @{ type='thread.started'; thread_id=$id }
    Say @{ type='item.started'; item=@{ id='1'; type='command_execution'; command='dir'; status='in_progress' } }
    Say @{ type='item.completed'; item=@{ id='2'; type='agent_message'; text=$nice } }
    if ($said -match 'REFUSED') { Say @{ type='turn.failed'; error=@{ message='Not logged in' } }; exit 1 }
    Say @{ type='turn.completed'; usage=@{ } }
  }
  'gemini' {
    Say @{ type='init'; session_id=$id; model='pretend-gemini' }
    Say @{ type='message'; role='user'; content='not to be shown' }
    Say @{ type='tool_use'; tool_name='run_shell_command'; tool_id='1'; parameters=@{ command='dir' } }
    Say @{ type='message'; role='assistant'; content='Hei '; delta=$true }; Say @{ type='message'; role='assistant'; content=$nice.Substring(4); delta=$true }
    if ($said -match 'REFUSED') { Say @{ type='result'; status='error'; error=@{ message='Not logged in' } }; exit 1 }
    Say @{ type='result'; status='success' }
  }
  'antigravity' {
    Say @{ event='init'; conversation_id=$id }
    Say @{ event='step_update'; step_update=@{ step_type='tool'; tool_name='run_command'; state='DONE'; tool_info=@{ parameters=@{ CommandLine='dir' } } } }
    Say @{ event='step_update'; step_update=@{ step_type='agent_response'; text_delta=$nice } }
    if ($said -match 'REFUSED') { Say @{ event='result'; result=@{ status='ERROR'; error='Not logged in' } }; exit 1 }
    Say @{ event='result'; result=@{ status='SUCCESS'; response=$nice; conversation_id=$id } }
  }
}
'@ | Set-Content "$work\pretend.ps1" -Encoding utf8
$paths = @{}
foreach ($k in 'claude', 'codex', 'gemini', 'antigravity') {
  $paths[$k] = "$work\$k tool.cmd"   # with a space, as in many user names
  [IO.File]::WriteAllText($paths[$k], "@echo off`r`necho %*>`"%~dp0$k.args`"`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0pretend.ps1`" $k`r`n")
}
function Args-Of($k) { [IO.File]::ReadAllText("$work\$k.args") }
function Said-To($k) { [IO.File]::ReadAllText("$work\$k.said") }

# ---- A pretend server for both kinds of API: first it wants a command run, then it answers.
$port = 18765; $made = "$work\made by the assistant.txt"
$server = Start-Job -ArgumentList $port, $work, $made {
  param($port, $work, $made)
  $l = New-Object Net.HttpListener; $l.Prefixes.Add("http://localhost:$port/"); $l.Start(); $n = 0
  while ($true) {
    $c = $l.GetContext(); $path = $c.Request.Url.AbsolutePath
    $body = (New-Object IO.StreamReader $c.Request.InputStream, ([Text.Encoding]::UTF8)).ReadToEnd()
    $n++; [IO.File]::WriteAllText("$work\request$n.json", "$path`n$($c.Request.Headers)`n$body")
    $nice = 'Hei ' + [char]0xE5 + [char]0xF8 + [char]0x20AC; $run = "Set-Content -LiteralPath '$made' 'yes'; 'it ran'"; $code = 200
    if ($path -eq '/stop') { $c.Response.Close(); $l.Close(); return }
    if ($path -like '*/models') { $o = @{ data=@(@{ id='models/pretend-b' }, @{ id='pretend-a' }) } }
    elseif ($body -match 'NOKEY') { $code = 401; $o = @{ error=@{ message='wrong key' } } }
    elseif ($path -like '*/messages') {
      if ($body -match 'tool_result') { $o = @{ model='pretend'; stop_reason='end_turn'; content=@(@{ type='text'; text=$nice }) } }
      else { $o = @{ model='pretend'; stop_reason='tool_use'; content=@(@{ type='thinking'; thinking=''; signature='keep-me' }, @{ type='tool_use'; id='t1'; name='powershell'; input=@{ command=$run } }) } }
    }
    elseif ($body -match '"role":"tool"') { $o = @{ model='pretend'; choices=@(@{ finish_reason='stop'; message=@{ role='assistant'; content=$nice } }) } }
    else { $o = @{ model='pretend'; choices=@(@{ finish_reason='tool_calls'; message=@{ role='assistant'; content=$null; note='keep-me'; tool_calls=@(@{ id='t1'; type='function'; function=@{ name='powershell'; arguments=(@{ command=$run } | ConvertTo-Json -Compress) } }) } }) } }
    $b = [Text.Encoding]::UTF8.GetBytes(($o | ConvertTo-Json -Depth 9 -Compress)); $c.Response.StatusCode = $code; $c.Response.ContentType = 'application/json'
    $c.Response.OutputStream.Write($b, 0, $b.Length); $c.Response.Close()
  }
}

[IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=0; visibleSeconds=1; folders=@()
  assistant=@{ provider=''; paths=$paths; models=@{ other='pretend-a'; claude='haiku' }; address="http://localhost:$port/v1"; fullAccess=$false; hotkeyDoes='off'; hotkey=@() } } | ConvertTo-Json -Depth 5))
$env:NEATWINDOWS_TEST_SAYS = "$work\says.txt"   # while this file is there, its lines are what is heard
$env:NEATWINDOWS_TEST_HEARS = "$work\hears.wav"   # and this is the sound of the microphone, for the Norwegian speech recognition
$app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru
try {
  Start-Sleep -Milliseconds 1200
  Start-Process $exe -ArgumentList "`"$cfg`" --assistant" -Wait
  Check 'the chat opens' { Window }
  if ('small' -in $wanted) {
  Check 'as a small box, with the keyboard in it' { -not (Whole) -and $A::FocusedElement.Current.Name -eq 'Ask the assistant' }
  Check 'and without an AI it says so' { (Shown 'error') -match 'Connect your own AI' }
  Close-Chat
  function Set-Popup($place, $width, $font) {
    Configure { param($c) $c.assistant.provider = 'claude'; $c.assistant | Add-Member popup @{ place=$place; width=$width; font=$font } -Force }
    Start-Sleep -Milliseconds 1700   # nothing shows that the settings were read
  }
  $scale = Get-Scale
  Set-Popup 'upper middle' 560 13; Open-Small
  $one = [In]::Rect([IntPtr](Window).Current.NativeWindowHandle)
  Ask "Hallo $aao"
  Check 'the answer comes in the small box, under the question' { (Shown 'user') -contains "Hallo $aao" -and "$(Shown 'reply')" -match 'Done' -and (Ready) -and -not (Whole) }
  $two = [In]::Rect([IntPtr](Window).Current.NativeWindowHandle)
  Check 'the box grows down for it, and stays where it was' { $two.T -eq $one.T -and $two.L -eq $one.L -and $two.B -gt $one.B }
  Shot 'small'
  Click-Box
  Check 'a click makes it the whole chat, with the conversation' { (Whole) -and (Texts 'You') -contains "Hallo $aao" }
  Check 'and the keyboard is in its box' { $A::FocusedElement.Current.Name -eq 'Ask the assistant' }
  Shot 'whole'
  Press 'Close'
  Check 'which its button closes' { -not (Window) }
  Open-Small; Start-Sleep -Milliseconds 700
  Check 'opened again it is small, without the old answer' { -not (Whole) -and @(Shown 'reply').Count -eq 0 }
  Key 0x1B; Key 0x1B $true
  Check 'Esc closes it' { -not (Window) }
  # Its place and size.
  $all0 = [Windows.Forms.Screen]::FromPoint([Windows.Forms.Cursor]::Position).Bounds
  Set-Popup 'bottom right' 400 18; Open-Small; Start-Sleep -Milliseconds 300
  $one = [In]::Rect([IntPtr](Window).Current.NativeWindowHandle)
  Check 'it has the chosen width (and room for its shadow)' { [Math]::Abs(($one.R - $one.L) - 448 * $scale) -le 2 }
  Check 'and the chosen place' { [Math]::Abs($all0.Right - $one.R) -le 80 -and $one.B -gt $all0.Top + $all0.Height * 0.8 }
  $at = (Named 'Ask the assistant' (Window) Edit).Current.BoundingRectangle.Y
  Ask 'More'
  Check 'there the answer is above the question field, which does not move' { $e = (Window).FindFirst($all, (New-Object $P $A::AutomationIdProperty, 'captions reply')); $now = (Named 'Ask the assistant' (Window) Edit).Current.BoundingRectangle.Y; $e -and $e.Current.BoundingRectangle.Bottom -le $now -and [Math]::Abs($now - $at) -le 2 }
  Shot 'small-bottom'
  Start-Process $exe -ArgumentList "`"$cfg`" --settings" -Wait
  Check 'it closes by itself some time after the user went elsewhere' { WaitFor { -not (Window) } 14000 }
  # The settings show each change for a moment.
  $set = { Window 'NeatWindows settings' }
  WaitFor { (Named 'AI assistant' (& $set) ListItem).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); $true } | Out-Null
  WaitFor { Named 'Width of the small box' (& $set) Slider } | Out-Null
  (Named 'Width of the small box' (& $set) Slider).GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue(700)
  Check 'a change in the settings shows an example' { Window 'NeatWindows assistant example' }
  Check 'and is saved' { (Config).assistant.popup.width -eq 700 -and (Config).assistant.popup.place -eq 'bottom right' }
  Check 'the example goes away, without the keyboard' { -not (Window 'NeatWindows assistant example') -and [Desk]::Front() -like "*'NeatWindows settings'*" }
  (& $set).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
  Set-Popup 'upper middle' 560 13
  Open-Chat; Press 'New chat'; Close-Chat
  Configure { param($c) $c.assistant.provider = '' }; Start-Sleep -Milliseconds 1700
  }
  Open-Chat
  if ('page' -in $wanted) {
  Check 'and without an AI it offers to connect one' { Named 'Connect an AI' (Window) Button }
  Press 'Connect an AI'
  Check 'which opens the settings on the page AI assistant' { Named 'Full access' (Window 'NeatWindows settings') CheckBox }

  # The settings page.
  $set = { Window 'NeatWindows settings' }
  Press 'AI' (& $set)
  Check 'all ten AIs can be chosen' { $script:menu = $A::RootElement.FindAll($all, (New-Object Windows.Automation.AndCondition (New-Object $P $A::ProcessIdProperty, $app.Id), (New-Object $P $A::ControlTypeProperty, ([Windows.Automation.ControlType]::MenuItem)))); @($menu | Where-Object { $_.Current.Name -in 'Claude Code', 'Codex', 'Gemini CLI', 'Antigravity CLI', 'Claude API', 'OpenAI API', 'Gemini API', 'OpenRouter', 'Ollama, on this PC', 'Another API' }).Count -eq 10 }   # the window's own menu counts too
  ($menu | Where-Object { $_.Current.Name -eq 'Claude Code' }).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
  Check 'the choice is saved' { (Config).assistant.provider -eq 'claude' }
  Check 'and the program is found' { Named "Found: $($paths.claude)" (& $set) }
  (Named 'Chat model' (& $set) Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('sonnet')
  Check 'the chat model is saved' { (Config).assistant.models.claude -eq 'sonnet' }
  Press 'Test the assistant' (& $set)
  Check 'the test gets an answer and names the model' { (& $set).FindFirst($all, (New-Object $P $A::AutomationIdProperty, 'assistant test')).Current.Name -like "It works: *Done.*(pretend-claude)" }
  Check 'and is not in the conversation' { @(Texts 'You').Count -eq 0 }
  $full = { (Named 'Full access' (& $set) CheckBox).GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern) }
  (& $full).Toggle(); Start-Sleep -Milliseconds 900
  Check 'full access asks first' { (& $full).Current.ToggleState -eq 'Off' -and -not (Config).assistant.fullAccess -and (Named 'Confirm: Full access' (& $set) Button) }
  Shot 'settings' 'NeatWindows settings'

  Press 'Confirm: Full access' (& $set)
  Check 'full access is saved' { (Config).assistant.fullAccess }
  (Window 'NeatWindows settings').GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
  Check 'and the chat says so' { (Head).Contains('Full access') }
  }

  if ('chat' -in $wanted) {
  # Claude Code, only looking things up.
  Provider 'claude' 'Claude Code'; Need $false; Press 'New chat'
  Ask "Hallo $aao"
  Check 'an answer comes, with every letter right' { (Texts 'Assistant') -contains "Hei $aao" -and (Texts 'Assistant') -contains 'Done.' }
  Check 'what it did is between, on one line' { (Texts 'Step') -contains 'Bash: echo one two' }
  Check 'it got the message as it was typed' { (Said-To claude) -eq "Hallo $aao" }
  Check 'without full access it may only look' { (Args-Of claude) -match 'dontAsk' -and (Args-Of claude) -notmatch 'bypassPermissions' }
  Check 'it is told how to behave, in a file that is gone afterwards' { $about = [IO.File]::ReadAllText("$work\claude.about"); $about -match 'NeatWindows' -and $about -match '# Ask first' -and (Args-Of claude) -match '-file "([^"]+)"' -and -not (Test-Path -LiteralPath $Matches[1]) }
  Check 'and to answer quickly' { (Args-Of claude) -match '--effort low' }
  Check 'it gets the chosen model, and no conversation yet' { (Args-Of claude) -match '--model (haiku|sonnet)' -and (Args-Of claude) -notmatch '--resume' }
  Check 'and it can be asked again' { Ready }
  Shot 'chat'
  Ask 'More'
  Check 'the next message goes on with the conversation' { (Said-To claude) -eq 'More' -and (Args-Of claude) -match '--resume session-claude-1' -and (Ready) }
  Ask 'BROKEN'
  Check 'what a program says when it breaks is shown' { (Texts 'Error') -match 'it broke on purpose' }
  Ask 'REFUSED'
  Check 'and where to sign in' { (Texts 'Error') -match 'Not logged in[\s\S]*sign' }
  Ask 'SLOW'
  Check 'it shows that it works' { (Texts 'Step') -contains 'Bash: wait' -and (Test-Path "$work\slow.pid") -and (Named 'Stop' (Window) Button) }
  Press 'Stop'
  Check 'and can be stopped' { (Texts 'Step') -contains 'Stopped' -and (Ready) }
  Check 'with all it had started' { -not (Get-Process -Id (Get-Content "$work\slow.pid") -ErrorAction Ignore) }
  Remove-Item "$work\slow.pid"; Ask 'SLOW'; WaitFor { Test-Path "$work\slow.pid" } | Out-Null
  Ask 'Instead this'
  Check 'told something new while it works, it stops and does that' { (Said-To claude) -eq 'Instead this' -and (Args-Of claude) -match '--resume' -and @(Texts 'You')[-1] -eq 'Instead this' -and @(Texts 'Assistant')[-1] -eq 'Done.' -and (Ready) }
  Check 'and what it did before has ended' { -not (Get-Process -Id (Get-Content "$work\slow.pid") -ErrorAction Ignore) }
  $before = @(Texts 'Assistant').Count; $t = [Diagnostics.Stopwatch]::StartNew()
  Ask 'OPENS'
  Check 'an answer is complete though something it opened goes on' { (Texts 'Assistant').Count -gt $before -and (Test-Path "$work\opened.pid") -and (Ready) }
  Check 'and what it opened stays open' { Get-Process -Id (Get-Content "$work\opened.pid") -ErrorAction Stop }
  Get-Process -Id (Get-Content "$work\opened.pid") -ErrorAction Ignore | Stop-Process -Force
  Press 'New chat'
  Check 'a new chat is empty' { @(Texts 'You').Count -eq 0 }
  Ask 'Fresh'
  Check 'and starts without the old conversation' { (Said-To claude) -eq 'Fresh' -and (Args-Of claude) -notmatch '--resume' -and (Ready) }

  Need $true; Ask 'Now all'
  Check 'then nothing holds it back, in a new conversation' { (Args-Of claude) -match 'bypassPermissions' -and (Args-Of claude) -notmatch '--resume' -and (Ready) }

  }

  if ('programs' -in $wanted) {
  # The other programs.
  Provider 'codex' 'Codex'; Need $true
  foreach ($x in @('codex', 'Codex', 'dangerously-bypass-approvals-and-sandbox', 'resume session-codex-1 -'),
      @('gemini', 'Gemini CLI', 'approval-mode yolo', 'resume session-gemini-1'),
      @('antigravity', 'Antigravity CLI', 'dangerously-skip-permissions', 'conversation session-antigravity-1')) {
    $k, $name, $free, $again = $x
    Provider $k $name; Press 'New chat'; Ask "Hallo $aao"
    Check "$name answers" { (Texts 'Assistant') -contains "Hei $aao" -and (Texts 'Step') -match ': dir' -and (Ready) }
    Check "$name gets the message, after what it has to know" { (Said-To $k).Contains("Hallo $aao") -and (Said-To $k) -match 'NeatWindows' }
    Check "$name has full access" { (Args-Of $k) -match $free }
    Ask 'More'
    Check "$name goes on with the conversation" { (Args-Of $k) -match $again -and (Said-To $k) -notmatch 'NeatWindows' -and (Ready) }
    Ask 'REFUSED'
    Check "$name says what went wrong" { (Texts 'Error') -match 'Not logged in' }
  }

  }

  if ('api' -in $wanted) {
  # An API like OpenAI's: the command is run here.
  Provider 'other' 'Another API'; Need $true; Press 'New chat'; Ask "Hallo $aao"
  Check 'an API answers' { (Texts 'Assistant') -contains "Hei $aao" -and (Ready) }
  Check 'and its command was run and shown' { (Test-Path $made) -and (Texts 'Step') -match '^Runs: Set-Content' }
  $r = Get-ChildItem "$work\request*.json" | Sort-Object LastWriteTime | Select-Object -Last 1 | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }
  Check 'it gets the output, and its own words back unchanged' { $r -match 'it ran' -and $r -match 'keep-me' }
  Ask 'NOKEY'
  Check 'a wrong key is named' { (Texts 'Error') -match 'key is missing or not accepted. wrong key' }
  Remove-Item $made
  Need $false; Press 'New chat'; Ask 'Without'
  Check 'without full access an API gets an answer too' { (Texts 'Assistant') -contains "Hei $aao" -and (Ready) }
  Check 'but its command is not run' { -not (Test-Path $made) }

  # The Messages API of Claude, straight from the program's code: its address cannot be changed in the settings.
  $code = [Reflection.Assembly]::LoadFrom($exe); $any = [Reflection.BindingFlags]'Public,NonPublic,Instance,Static'
  $turnType = $code.GetType('NeatWindows.Turn'); $provider = $code.GetType('NeatWindows.Provider').GetMethod('Of').Invoke($null, @('anthropic'))
  $turn = [Activator]::CreateInstance($turnType); $script:words = ''
  foreach ($f in @{ Said = "Hallo $aao"; Model = 'claude-opus-5-6'; Full = $true; Provider = $provider; Address = "http://localhost:$port/v1" }.GetEnumerator()) { $turnType.GetField($f.Key).SetValue($turn, $f.Value) }
  $turnType.GetField('Words').SetValue($turn, [Action[string]] { param($s) $script:words += $s })
  foreach ($f in 'Step', 'Uses') { $turnType.GetField($f).SetValue($turn, [Action[string]] { }) }
  $talker = [Activator]::CreateInstance($code.GetType('NeatWindows.ApiTalker'))
  $talker.GetType().GetMethod('Answer').Invoke($talker, @($turn))
  Check 'the Claude API answers after running a command' { $words -eq "Hei $aao" -and (Test-Path $made) }
  $r = Get-ChildItem "$work\request*.json" | Sort-Object LastWriteTime | Select-Object -Last 1 | ForEach-Object { [IO.File]::ReadAllText($_.FullName) }
  Check 'and gets its blocks back unchanged' { $r -match '"signature":"keep-me"' -and $r -match '"tool_use_id":"t1"' -and $r -match 'anthropic-version' }

  # A key is kept, but nowhere in plain text.
  $keys = $code.GetType('NeatWindows.AssistantKeys')
  $keys.GetMethod('Set').Invoke($null, @('test', 'not-a-real-key')) | Out-Null
  Check 'a key is kept' { $keys.GetMethod('Get').Invoke($null, @('test')) -eq 'not-a-real-key' }
  Check 'encrypted' { -not [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes("$env:LOCALAPPDATA\NeatWindows\ai.keys")).Contains('not-a-real-key') }
  $keys.GetMethod('Set').Invoke($null, @('test', '')) | Out-Null
  Check 'and can be removed' { $keys.GetMethod('Get').Invoke($null, @('test')) -eq '' }
  }

  if ('keys' -in $wanted) {
  # The hotkey: Ctrl+Alt+F23.
  Provider 'claude' 'Claude Code'; Ask 'Without'; Check 'it answers' { Ready }
  Configure { param($c) $c.assistant.hotkeyDoes = 'chat'; $c.assistant.hotkey = @('ControlKey', 'Menu', 'F23') }
  Check 'the keys of an older version open the chat' { "$((Config).assistant.chatKeys)" -eq 'ControlKey Menu F23' -and -not (Config).assistant.hotkey }
  function Keys-Down { Key 0x11; Key 0x12; Key 0x86; Key 0x86 $true; Key 0x12 $true; Key 0x11 $true }
  Put 'half a question'
  (Window).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
  Check 'the chat closes' { -not (Window) }
  Keys-Down
  Check 'the hotkey opens it, with what was typed before' { (Named 'Ask the assistant' (Window) Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value -eq 'half a question' }
  Check 'as the small box' { -not (Whole) }
  Open-Chat
  Check 'and a click shows the conversation' { (Texts 'You') -contains 'Without' }
  Check 'with the keyboard in the box' { $A::FocusedElement.Current.Name -eq 'Ask the assistant' }
  # Another window comes in front. The hotkey then has to bring the chat back, and not close it.
  Start-Process $exe -ArgumentList "`"$cfg`" --settings" -Wait
  Check 'another window comes in front' { [Desk]::Front() -like "*'NeatWindows settings'*" }
  Keys-Down
  Check 'the hotkey brings the chat back to the front' { [Desk]::Front() -like "*'NeatWindows assistant'*" }
  Keys-Down
  Check 'the hotkey closes it again' { -not (Window) }
  # Keys that Windows cannot watch for us: two of Ctrl, Alt and Shift alone. Not when they are part of something else.
  function Choose($k) { $before = (Get-Item $cfg).LastWriteTimeUtc; Configure { param($c) $c.assistant.chatKeys = $k }; WaitFor { (Get-Item $cfg).LastWriteTimeUtc -ne $before } | Out-Null; Start-Sleep -Milliseconds 1700 }   # nothing shows that the keys were read
  Choose @('ControlKey', 'ShiftKey')
  Key 0x11; Key 0x10; Key 0x86; Key 0x86 $true; Key 0x10 $true; Key 0x11 $true; Start-Sleep -Milliseconds 700
  Check 'Ctrl + Shift does nothing together with another key' { -not (Window) }
  Key 0x11; Key 0x10; Key 0x10 $true; Key 0x11 $true
  Check 'but opens the chat alone' { Window }
  (Window).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
  Choose @('F22'); Key 0x85; Key 0x85 $true
  Check 'one key is enough' { Window }
  (Window).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
  # Choosing them in the settings, by pressing.
  Start-Process $exe -ArgumentList "`"$cfg`" --settings" -Wait
  $nav = New-Object Windows.Automation.AndCondition (New-Object $P $A::NameProperty, 'AI assistant'), (New-Object $P $A::ControlTypeProperty, ([Windows.Automation.ControlType]::ListItem))
  WaitFor { (Window 'NeatWindows settings').FindFirst($all, $nav).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); $true } | Out-Null
  WaitFor { Named 'Voice keys' (Window 'NeatWindows settings') Button } | Out-Null
  Press 'Voice keys' (Window 'NeatWindows settings'); Key 0x85; Key 0x85 $true
  Check 'the same keys for two things are refused, in words' { "$((Config).assistant.voiceKeys)" -eq 'F22' -and (Named 'Another hotkey of NeatWindows has these keys. Choose others.' (Window 'NeatWindows settings')) }
  Press 'Voice keys' (Window 'NeatWindows settings'); Key 0x10; Key 0x84; Key 0x84 $true; Key 0x10 $true
  Check 'each has keys of its own' { "$((Config).assistant.voiceKeys)" -eq 'ShiftKey F21' -and "$((Config).assistant.chatKeys)" -eq 'F22' }
  Shot 'keys' 'NeatWindows settings'
  Press 'No voice keys' (Window 'NeatWindows settings')
  Check 'and can be without' { @((Config).assistant.voiceKeys).Count -eq 0 }
  (Window 'NeatWindows settings').GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
  }
  if ('widget' -in $wanted) {
  Open-Chat
  Provider 'claude' 'Claude Code'; Press 'New chat'
  Press 'Assistant settings'; WaitFor { Window 'NeatWindows settings' } | Out-Null
  Press 'Add assistant widget' (Window 'NeatWindows settings')
  Check 'the widget is added' { (Config).widgets.kind -contains 'assistant' }
  (Window 'NeatWindows settings').GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
  $mine = New-Object $P $A::ProcessIdProperty, $app.Id; $box = New-Object $P $A::NameProperty, 'Ask the assistant'
  function Widget { $A::RootElement.FindAll('Children', $mine) | Where-Object { $_.Current.Name -ne 'NeatWindows assistant' -and $_.FindFirst($all, $box) } | Select-Object -First 1 }
  Check 'and shows on the desktop' { Widget }
  (Named 'Ask the assistant' (Widget) Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('From the widget'); Press 'Send' (Widget)
  Check 'it can be asked there' { Named 'Assistant' (Widget) Edit }
  Check 'and the window shows the same conversation' { (Texts 'You') -contains 'From the widget' -and (Texts 'Assistant') -contains 'Done.' -and (Ready) }
  $h = [IntPtr](Widget).Current.NativeWindowHandle; $r = [In]::Rect($h); $b = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($b); $dc = $g.GetHdc(); [In]::PrintWindow($h, $dc, 2) | Out-Null; $g.ReleaseHdc($dc); $b.Save("$work\widget.png"); $g.Dispose(); $b.Dispose()
  }

  if ('voice' -in $wanted) {
  # Listening. Not on a PC with a user: it would turn on their microphone. The VM has nobody who speaks, so only what is said then is checked.
  if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'VirtualBox') { 'SKIPPED: the voice is only tried in the VM' }
  else {
    Open-Chat
    Provider 'claude' 'Claude Code'; Press 'New chat'
    function Glows { @($A::RootElement.FindAll('Children', (New-Object $P $A::NameProperty, 'NeatWindows glow'))).Count }
    $script:lit = 0
    function State { $e = (Window).FindFirst($all, (New-Object $P $A::AutomationIdProperty, 'assistant state')); if ($e) { $e.Current.Name } }
    Put 'before '; Press 'Speak'
    $script:seen = @(); $t = [Diagnostics.Stopwatch]::StartNew(); do { $now = State; $lit = [Math]::Max($lit, (Glows)); if ($now -and $now -notin $seen) { $script:seen += $now }; Start-Sleep -Milliseconds 50 } while ($t.ElapsedMilliseconds -lt 25000 -and -not ($now -and $now -notin 'Listening...', 'Getting ready to listen...'))
    "      it said: $($seen -join ' / ')"
    Check 'listening ends with what is wrong, or that nothing was heard' { $seen[-1] -match 'Nothing was heard|could not listen' }
    Check 'without a microphone nothing says that it listens' { $lit -eq 0 -and $seen -notcontains 'Listening...' }
    # Talking, straight from the program's code: nobody can speak a question here.
    $code = [Reflection.Assembly]::LoadFrom($exe); $n = { param($t) $code.GetType("NeatWindows.$t") }
    (& $n Theme).GetMethod('Use').Invoke($null, @([Activator]::CreateInstance((& $n Look)).Check()))
    $o = [Activator]::CreateInstance((& $n AssistantOptions)).Check(); $o.provider = 'claude'; $o.paths['claude'] = $paths.claude
    $get = [Linq.Expressions.Expression]::Lambda([Linq.Expressions.Expression]::Constant($o)).Compile()
    $chat = [Activator]::CreateInstance((& $n Chat), @(, $get)); $voice = [Activator]::CreateInstance((& $n Voice), @($chat, $get))
    $frames = { param($ms, $until) $t = [Diagnostics.Stopwatch]::StartNew(); while ($t.ElapsedMilliseconds -lt $ms -and -not (& $until)) { [Windows.Forms.Application]::DoEvents(); [Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([Action] { }, 'Background'); Start-Sleep -Milliseconds 20 }; [bool](& $until) }
    $listens = { param($yes) $voice.GetType().GetMethod('Listening').Invoke($voice, @('me', $yes)) }
    & $listens $true; $lit = Glows; & $listens $false
    Check 'a glow is along the four edges while it listens' { $lit -eq 4 }
    Check 'and goes away' { (Glows) -eq 0 }
    $chat.GetType().GetMethod('Send').Invoke($chat, @('Hallo', 'en-US')) | Out-Null
    $on = { $voice.GetType().GetProperty('Talking').GetValue($voice) }
    $talked = & $frames 15000 $on; $lit = Glows
    if ($talked) { Start-Sleep -Milliseconds 200; $b = New-Object Drawing.Bitmap ([Windows.Forms.Screen]::PrimaryScreen.Bounds.Width), ([Windows.Forms.Screen]::PrimaryScreen.Bounds.Height); $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("$work\glow.png") }
    Check 'the answer to a spoken question is read aloud, with the glow' { $talked -and $lit -eq 4 }
    $ended = & $frames 15000 { -not (& $on) }
    Check 'and the glow goes when it is done' { $ended -and (Glows) -eq 0 }
    Check 'and it knew that its answer is heard' { (Said-To claude) -match '^Hallo[\s\S]*read aloud' }

    # The natural voices: the real download, and each kind of answer.
    $pack = (& $n VoicePack).GetField('Files').GetValue($null); $get = { param($p) $pack.GetType().GetProperty($p).GetValue($pack) }; $t = [Diagnostics.Stopwatch]::StartNew()
    $pack.GetType().GetMethod('Download').Invoke($pack, @())
    & $frames 280000 { -not (& $get 'Busy') } | Out-Null
    "      downloaded in $([int]$t.Elapsed.TotalSeconds) s  $(& $get 'Problem')"
    Check 'the natural voices are downloaded' { & $get 'Installed' }
    $engine = [Activator]::CreateInstance((& $n VoiceEngine)); $say = $engine.GetType().GetMethod('Say')
    foreach ($x in @(0, 'en', 'The update is done.'), @(0, 'en', 'There are 3 new files, and it costs $25.'), @(9, 'da', "Opdateringen er f$([char]0xE6)rdig.")) {
      $t.Restart(); $wav = $say.Invoke($engine, @([int]$x[0], $x[1], [double]1, $x[2])); $loud = 0; for ($i = 44; $i -lt $wav.Length - 1; $i += 202) { $loud = [Math]::Max($loud, [Math]::Abs([int][BitConverter]::ToInt16($wav, $i))) }
      Check ("a natural voice speaks: {0:n1} s of sound after {1:n1} s" -f (($wav.Length - 44) / 88200), $t.Elapsed.TotalSeconds) { $wav.Length -gt 60000 -and $loud -gt 2000 }
    }
    $helpers = { @(Get-CimInstance Win32_Process -Filter "Name='NeatWindows-test.exe'" | Where-Object CommandLine -match 'voice-engine').Count }
    Check 'in a program of its own' { (& $helpers) -eq 1 }
    $engine.GetType().GetMethod('Close').Invoke($engine, @())
    Check 'that ends with it' { (& $helpers) -eq 0 }
    $o.voice = 'natural:M2'; $o.voiceVolume = 50; $chat.GetType().GetMethod('Send').Invoke($chat, @('Again', 'en-US')) | Out-Null
    Check 'an answer is read with it' { (& $frames 20000 $on) -and (& $helpers) -eq 1 }
    & $frames 15000 { -not (& $on) } | Out-Null; $voice.GetType().GetMethod('Close').Invoke($voice, @())

    $pack.GetType().GetMethod('Remove').Invoke($pack, @())
    Check 'the voices can be removed again' { -not (Test-Path "$env:LOCALAPPDATA\NeatWindows\voices") }

    # The Norwegian ones. The large need a graphics card, which the VM has not: here only that a small one takes over.
    $pack = (& $n NorwegianVoice).GetField('Small').GetValue($null); $t.Restart()
    $pack.GetType().GetMethod('Download').Invoke($pack, @()); & $frames 280000 { -not (& $get 'Busy') } | Out-Null
    Check "the small Norwegian voices are downloaded ($([int]$t.Elapsed.TotalSeconds) s) $(& $get 'Problem')" { & $get 'Installed' }
    $piper = { @(Get-Process piper -ErrorAction Ignore).Count }; $o.voice = ''
    foreach ($id in 'norwegian:small2', 'norwegian:F1') {
      $o.norwegianVoice = $id; $chat.GetType().GetMethod('Send').Invoke($chat, @('Igjen', 'nb-NO')) | Out-Null
      $talked = & $frames 20000 $on; $running = & $piper
      Check "an answer to Norwegian is read by a small voice, with $id chosen (talks: $talked, programs: $running)" { $talked -and $running -eq 1 }
      & $frames 20000 { -not (& $on) } | Out-Null
    }
    $say = (& $n Norwegian).GetMethod('Words').Invoke($null, @([string]'Klokka 14.30 er 45 % av 212 GB brukt, 3. mars.'))
    Check "numbers are written out ($say)" { $say -match '^Klokka fjorten tretti er \S+ prosent av to hundre og tolv gigabyte brukt, tredje mars\.$' }
    $voice.GetType().GetMethod('Close').Invoke($voice, @()); $pack.GetType().GetMethod('Remove').Invoke($pack, @())
    Check 'they can be removed again, and their program has ended' { -not (Test-Path "$env:LOCALAPPDATA\NeatWindows\norwegian-small") -and (& $piper) -eq 0 }
    $typed = (Named 'Ask the assistant' (Window) Edit).GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).Current.Value
    Check "and what was typed is still there ('$typed')" { $typed -like 'before*' }
  }
  }
  if ('talk' -in $wanted) {
  if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'VirtualBox') { 'SKIPPED: talking is only tried in the VM' }
  else {
    Open-Chat
    Provider 'claude' 'Claude Code'; Press 'New chat'
    Configure { param($c) $c.assistant.voiceKeys = @('F21'); $c.assistant.captions = @{ on = $true; stay = 3; messages = 3 } }
    Check 'the settings are read' { (Config).assistant.captions.width -eq 340 -and (Config).assistant.captions.stay -eq 3 }
    (Window).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    # Talking without the chat. There is no microphone, so it says so, in the small window or in a message.
    Start-Process $exe -ArgumentList "`"$cfg`" --talk" -Wait
    Watch { $now -match 'Nothing was heard|could not listen' }
    Check 'the small window shows what it does, without the chat' { $seen -match 'isten' -and -not (Window) }
    Check 'and what went wrong' { $seen[-1] -match 'Nothing was heard|could not listen' }
    Shot 'captions' 'NeatWindows captions'
    Check 'and goes away by itself' { WaitFor { -not (Window 'NeatWindows captions') } 12000 }

    # A whole conversation, with pretend speech. The program answers with a question, so it listens again by itself.
    function Speak($lines) { [IO.File]::WriteAllLines("$work\says.txt", [string[]]$lines); Voice-Key }
    Speak 'ASKS me', 'And more'
    Watch { (Told) -eq 'And more' -and -not (Window 'NeatWindows captions') }
    Check 'what is heard is shown and sent, and the answer read' { $seen -match '^Listening / ASKS me' -and $seen -match '^Working' -and $seen -match '^Talking.*Shall I' }
    Check 'it listens again after a question, and ends after an answer' { (Told) -eq 'And more' -and [IO.File]::ReadAllText("$work\says.txt") -eq '' -and -not (Window 'NeatWindows captions') }
    Remove-Item "$work\slow.pid" -ErrorAction Ignore
    Speak 'SLOW job'; Watch { $seen -match '^Talking' -and $now -match '^Working' }; Speak 'Instead this'
    Watch { (Told) -eq 'Instead this' -and -not (Window 'NeatWindows captions') }
    Check 'the new answer is read from its first word' { @($seen -match '^Talking.*Hei').Count -gt 0 }
    Check 'it can be told something new while it works' { (Told) -eq 'Instead this' -and -not (Get-Process -Id (Get-Content "$work\slow.pid") -ErrorAction Ignore) }
    Check 'and is quiet at the end' { -not (Window 'NeatWindows captions') }
    Remove-Item "$work\slow.pid"
    Speak 'SLOW job'; WaitFor { Test-Path "$work\slow.pid" } | Out-Null
    Key 0x1B; Key 0x1B $true; Start-Sleep -Milliseconds 1300
    Check 'Esc once does nothing' { Get-Process -Id (Get-Content "$work\slow.pid") -ErrorAction Stop }
    Key 0x1B; Key 0x1B $true; Start-Sleep -Milliseconds 150; Key 0x1B; Key 0x1B $true
    Check 'twice stops everything' { -not (Get-Process -Id (Get-Content "$work\slow.pid") -ErrorAction Ignore) }
    Speak 'BRIEF ASKS'; Watch { $seen -match '^Talking' -and $now -match '^Working' }; Speak '...'; WaitFor { Test-Path "$work\brief.done" } 12000 | Out-Null; Start-Sleep -Milliseconds 800   # the answer comes right after it, and is not shown while something new is asked
    Voice-Key; Watch { $seen -match '^Talking' -and $now -match '^Listening' } 15000
    Check 'an answer that came while it listened is read afterwards, and its question heard' { @($seen -match '^Talking').Count -gt 0 -and $seen[-1] -match '^Listening' }
    Key 0x1B; Key 0x1B $true; Start-Sleep -Milliseconds 150; Key 0x1B; Key 0x1B $true; Start-Sleep -Milliseconds 300
    Speak 'Not heard'; WaitFor { (Small) -match '^Listening' } | Out-Null; Voice-Key; Start-Sleep -Milliseconds 1800
    Check 'the keys also stop listening' { (Told) -eq 'BRIEF ASKS' }
    Remove-Item "$work\says.txt"

    # What it shows of a conversation, from the program itself.
    $code = [Reflection.Assembly]::LoadFrom($exe); $n = { param($t) $code.GetType("NeatWindows.$t") }
    (& $n Theme).GetMethod('Use').Invoke($null, @([Activator]::CreateInstance((& $n Look)).Check())); $o = [Activator]::CreateInstance((& $n AssistantOptions)).Check()
    $c = [Activator]::CreateInstance((& $n Captions)); $line = & $n ChatLine; $lines = [Activator]::CreateInstance([Collections.Generic.List``1].MakeGenericType($line))
    foreach ($x in @('User', 'How much space is left?'), @('Reply', '212 GB of 931 GB are free on C.')) { $l = [Activator]::CreateInstance($line); $line.GetField('Kind').SetValue($l, [Enum]::Parse((& $n ChatKind), $x[0])); $l.Text = $x[1]; $lines.Add($l) }
    $c.GetType().GetMethod('Set').Invoke($c, @($lines, 'And on', 'Listening', '', $o.captions)); 1..20 | ForEach-Object { [Windows.Threading.Dispatcher]::CurrentDispatcher.Invoke([Action] { }, 'Background'); Start-Sleep -Milliseconds 30 }
    $b = New-Object Drawing.Bitmap 700, 300; $g = [Drawing.Graphics]::FromImage($b); $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $g.CopyFromScreen($s.Right - 700, $s.Bottom - 300, 0, 0, $b.Size); $b.Save("$work\captions2.png")
    Check 'it lies in the chosen corner and takes no keyboard' { $c.Left -gt $s.Width / 2 -and $c.Top -gt $s.Height / 2 -and -not $c.IsActive }
    $c.Close()
  }
  }
  if ('norwegian' -in $wanted) {
  if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'VirtualBox') { 'SKIPPED: the Norwegian speech recognition is only tried in the VM' }
  else {
    $folder = "$env:LOCALAPPDATA\NeatWindows\speech"; if (Test-Path $folder) { Remove-Item $folder -Recurse }   # of a test that was cut off
    Open-Chat
    Provider 'claude' 'Claude Code'; Press 'New chat'
    Configure { param($c) $c.assistant.voiceKeys = @('F21'); $c.assistant.captions = @{ on = $true; stay = 3; messages = 3 }; $c.assistant | Add-Member speech 'norwegian' -Force }
    Start-Sleep -Milliseconds 1500
    (Window).GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
    $ended = { $now -and $now -notmatch '^(Getting ready|Listening|Writing)' }
    Voice-Key; Watch $ended
    Check 'without its files it says so, and Windows does not take over' { $seen[-1] -match 'not downloaded' }

    Start-Process $exe -ArgumentList "`"$cfg`" --settings" -Wait
    $set = { Window 'NeatWindows settings' }; Check 'the settings open' { & $set }
    (Named 'AI assistant' (& $set) ListItem).GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $state = { (& $set).FindFirst($all, (New-Object $P $A::AutomationIdProperty, 'norwegian state')).Current.Name }
    Check 'the settings say it too' { (& $state) -like 'Not downloaded yet*' }
    $t = [Diagnostics.Stopwatch]::StartNew(); Press 'Norwegian' (& $set)
    Check 'the download shows how far it is' { (& $state) -match '^Downloading: \d+ %' }
    WaitFor { (& $state) -notmatch '^Downloading' } 400000 | Out-Null; "      after $([int]$t.Elapsed.TotalSeconds) s: $(& $state)"
    Check 'the Norwegian speech recognition is downloaded and chosen' { (& $state) -eq 'Downloaded and in use.' -and (Config).assistant.speech -eq 'norwegian' }
    Shot 'norwegian' 'NeatWindows settings'

    Voice-Key; Watch $ended
    Check 'without a microphone that works it says so' { $seen[-1] -match 'could not listen|no sound at all|Nothing was heard' }   # the last if the VM has one that is silent
    # A voice of Windows. English, because the VM has no Norwegian one: it is written down in Norwegian all the same.
    Add-Type -AssemblyName System.Speech; $s = New-Object Speech.Synthesis.SpeechSynthesizer
    $s.SetOutputToWaveFile("$work\hears.wav", (New-Object Speech.AudioFormat.SpeechAudioFormatInfo 16000, 'Sixteen', 'Mono')); $s.Speak('What time is it?'); $s.Dispose()
    $t.Restart(); Voice-Key; Watch { (Told) -match 'klokk|tid' -and -not (Window 'NeatWindows captions') } 90000
    Check "what is said is written down in Norwegian and sent ($(Told), $([int]$t.Elapsed.TotalSeconds) s)" { (Told) -match '^[^?]*(klokk|tid)[^?]*\?$' }   # once
    Check 'it shows when the microphone is off again' { $seen -match '^Listening' -and $seen -match '^Writing it down' }
    $helpers = { @(Get-CimInstance Win32_Process -Filter "Name='NeatWindows-test.exe'" | Where-Object CommandLine -match 'speech-engine') }
    Check 'in a program of its own' { @(& $helpers).Count -eq 1 }; "      with$((& $helpers).CommandLine -replace '.*speech-engine', '')"
    Voice-Key; WaitFor { (Small) -match '^Writing' } 20000 | Out-Null; Remove-Item "$work\claude.said"; Voice-Key; Start-Sleep 6
    Check 'the keys also stop it while it writes' { -not (Told) -and -not (Window 'NeatWindows captions') }

    # English shares the engine with it.
    $state = { (& $set).FindFirst($all, (New-Object $P $A::AutomationIdProperty, 'english state')).Current.Name }
    $t.Restart(); Press 'English' (& $set); WaitFor { (& $state) -notmatch '^Downloading' } 400000 | Out-Null; "      English after $([int]$t.Elapsed.TotalSeconds) s: $(& $state)"
    Check 'the English speech recognition is downloaded and chosen' { (& $state) -eq 'Downloaded and in use.' -and (Config).assistant.speech -eq 'english' }
    Shot 'english' 'NeatWindows settings'
    Press 'Norwegian' (& $set); WaitFor { -not (Test-Path "$folder\norwegian.bin") } | Out-Null
    Check 'without the Norwegian one, English stays complete' { -not (Test-Path "$folder\norwegian.bin") -and (& $state) -eq 'Downloaded and in use.' -and (Config).assistant.speech -eq 'english' }
    Remove-Item "$work\claude.said" -ErrorAction Ignore; $t.Restart(); Voice-Key; Watch { (Told) -and -not (Window 'NeatWindows captions') } 90000
    Check "the same is written down in English ($(Told), $([int]$t.Elapsed.TotalSeconds) s)" { (Told) -match '^What time is it\?$' }
    Press 'English' (& $set)
    Check 'it can be removed again' { -not (Test-Path $folder) -and -not (Config).assistant.speech -and @(& $helpers).Count -eq 0 }
  }
  }
  Check 'nothing went wrong in the program' { -not (Test-Path "$cfg.errors.log") -and -not $app.HasExited }
}
finally {
  foreach ($k in 0x10, 0x11, 0x12, 0x84, 0x85, 0x86) { Key $k $true }
  if (Test-Path "$cfg.errors.log") { Get-Content "$cfg.errors.log" -TotalCount 20 }
  Stop-App $app
  try { Invoke-WebRequest "http://localhost:$port/stop" -UseBasicParsing | Out-Null } catch { }   # a job that waits for a request cannot be stopped
  Wait-Job $server -Timeout 5 | Out-Null; Remove-Job $server -Force
  foreach ($f in 'slow.pid', 'opened.pid') { if (Test-Path "$work\$f") { Get-Process -Id (Get-Content "$work\$f") -ErrorAction Ignore | Where-Object ProcessName -in 'ping', 'powershell' | Stop-Process -Force } }
}
"$($script:failed) failed, $([int]$clock.Elapsed.TotalSeconds) s"
exit [int]($script:failed -gt 0)
