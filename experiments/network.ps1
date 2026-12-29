# Files on a mapped drive and in a shared folder: their icons and names come in later, and a server that stops answering
# must not stop the program. The server is in this script (WebDAV on port 8099 of this PC). Windows' WebClient service has to
# be there, and is started by it. If it was off, it is stopped again, which needs an administrator. Its files are in
# %TEMP%\neatwindows-network.
$ErrorActionPreference = 'Stop'
Add-Type -Path "$PSScriptRoot\..\DesktopView.cs"
Add-Type -AssemblyName System.Drawing, System.Windows.Forms
. "$PSScriptRoot\desktop.ps1"
Add-Type @"
using System; using System.Collections.Generic; using System.IO; using System.Net; using System.Net.Sockets; using System.Runtime.InteropServices; using System.Text; using System.Threading;
public static class Dav {
  static string dir; static volatile bool hang; public static int Asked;
  public static void Start(string folder, int port) { dir = folder; var l = new TcpListener(IPAddress.Loopback, port); l.Start();
    new Thread(() => { for (;;) { TcpClient c = l.AcceptTcpClient(); new Thread(() => { try { Serve(c); } catch (Exception) { } finally { c.Close(); } }) { IsBackground = true }.Start(); } }) { IsBackground = true }.Start(); }
  // While it hangs it takes every question and answers none, like a server that has crashed.
  public static void Hang(bool on) { hang = on; }
  static void Serve(TcpClient c) {
    var s = c.GetStream();
    for (;;) {
      var head = new StringBuilder(); int b;
      while (!head.ToString().EndsWith("\r\n\r\n")) { if ((b = s.ReadByte()) < 0) return; head.Append((char)b); }
      string[] lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None), first = lines[0].Split(' ');
      int length = 0, depth = 0;
      foreach (string l in lines) { string low = l.ToLowerInvariant(); if (low.StartsWith("content-length:")) length = int.Parse(l.Substring(15)); if (low.StartsWith("depth:") && low.Contains("1")) depth = 1; }
      for (; length > 0; length--) s.ReadByte();
      Asked++; while (hang) Thread.Sleep(30);
      string name = Uri.UnescapeDataString(first[1]).Trim('/'), path = Path.Combine(dir, name.Replace('/', '\\')), more = ""; byte[] body = new byte[0]; string state = "200 OK";
      if (first[0] == "OPTIONS") more = "Allow: OPTIONS, GET, HEAD, PROPFIND\r\nDAV: 1\r\nMS-Author-Via: DAV\r\n";
      else if (first[0] == "PROPFIND" && (Directory.Exists(path) || File.Exists(path))) {
        var x = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?><D:multistatus xmlns:D=\"DAV:\">"); One(x, path, name);
        if (depth == 1 && Directory.Exists(path)) foreach (string f in Directory.GetFileSystemEntries(path)) One(x, f, (name + "/" + Path.GetFileName(f)).TrimStart('/'));
        body = Encoding.UTF8.GetBytes(x + "</D:multistatus>"); state = "207 Multi-Status"; more = "Content-Type: text/xml; charset=\"utf-8\"\r\n"; }
      else if ((first[0] == "GET" || first[0] == "HEAD") && File.Exists(path)) { body = File.ReadAllBytes(path); more = "Content-Type: application/octet-stream\r\n"; }
      else state = "404 Not Found";
      byte[] top = Encoding.ASCII.GetBytes("HTTP/1.1 " + state + "\r\n" + more + "Content-Length: " + body.Length + "\r\n\r\n");
      s.Write(top, 0, top.Length); if (first[0] != "HEAD") s.Write(body, 0, body.Length); s.Flush();
    } }
  static void One(StringBuilder x, string path, string name) {
    bool folder = Directory.Exists(path); DateTime t = File.GetLastWriteTimeUtc(path);
    x.Append("<D:response><D:href>/" + Uri.EscapeUriString(name) + (folder && name != "" ? "/" : "") + "</D:href><D:propstat><D:prop><D:displayname>" + Path.GetFileName(path) + "</D:displayname><D:getlastmodified>" + t.ToString("r") + "</D:getlastmodified><D:creationdate>" + t.ToString("s") + "Z</D:creationdate>"
      + (folder ? "<D:resourcetype><D:collection/></D:resourcetype>" : "<D:resourcetype/><D:getcontentlength>" + new FileInfo(path).Length + "</D:getcontentlength>") + "</D:prop><D:status>HTTP/1.1 200 OK</D:status></D:propstat></D:response>"); }
  [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] class Resource { public int Scope, Type = 1, Display, Usage; public string Local, Remote, Comment, Provider; }
  [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetAddConnection2(Resource r, string password, string user, int flags);
  [DllImport("mpr.dll", CharSet = CharSet.Unicode)] static extern int WNetCancelConnection2(string name, int flags, bool force);
  public static int Map(string drive, string to) { return WNetAddConnection2(new Resource { Local = drive, Remote = to }, null, null, 4 /* temporary */); }
  public static int Unmap(string drive) { return WNetCancelConnection2(drive, 0, true); }
}
public static class In {
  [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, uint f, IntPtr e);
  [DllImport("user32.dll")] static extern void mouse_event(uint f, int x, int y, int d, IntPtr e);
  [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [StructLayout(LayoutKind.Sequential)] struct PT { public int x, y; }
  [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static uint At(int x, int y) { uint p; GetWindowThreadProcessId(WindowFromPoint(new PT { x = x, y = y }), out p); return p; }
  public static void To(int x, int y) { SetCursorPos(x, y); }
  public static void Press(int k) { keybd_event((byte)k, 0, 0, IntPtr.Zero); Thread.Sleep(60); keybd_event((byte)k, 0, 2, IntPtr.Zero); }
  public static void Click(int x, int y, int times) { SetCursorPos(x, y); Thread.Sleep(60); for (; times > 0; times--) { mouse_event(2, 0, 0, 0, IntPtr.Zero); Thread.Sleep(20); mouse_event(4, 0, 0, 0, IntPtr.Zero); Thread.Sleep(20); } }
}
"@
[In]::SetProcessDPIAware() | Out-Null
$exe = "$PSScriptRoot\NeatWindows-test.exe"
$script:failed = 0
function Check($what, $ok, $ms = 5000) {   # a block is tried until it holds, for at most ms milliseconds
  $t = [Diagnostics.Stopwatch]::StartNew()
  if ($ok -is [scriptblock]) { $try = $ok; do { try { $ok = & $try } catch { $ok = $false }; if (-not $ok) { Start-Sleep -Milliseconds 10 } } while (-not $ok -and $t.ElapsedMilliseconds -lt $ms) }
  if (-not $ok) { $script:failed++; Shot "failed-$script:failed"; $what += "  [in front: $([Desk]::Front())]" }
  '{0}  {1}  ({2} ms)' -f $(if ($ok) { 'ok  ' } else { 'FAIL' }), $what, $t.ElapsedMilliseconds }
function Shot($name) { $s = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $b = New-Object Drawing.Bitmap $s.Width, $s.Height; $g = [Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0, 0, 0, 0, $b.Size); $b.Save("$work\$name.png"); $g.Dispose(); $b.Dispose() }

$service = Get-Service WebClient -ErrorAction Ignore
if (-not $service) { 'SKIPPED: this PC has no WebClient service'; exit 2 }
$wasOn = $service.Status -eq 'Running'
if (-not (Wait-Idle 6 50)) { 'SKIPPED: the PC is in use'; exit 2 }
$work = Join-Path $env:TEMP 'neatwindows-network'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
$share = (New-Item -ItemType Directory "$work\files\share").FullName; $work = Split-Path (Split-Path $share); $cfg = "$work\config.json"
# Programs whose own description differs from the name of the file, so that the name shows that they were read.
Copy-Item "$env:WINDIR\System32\charmap.exe" "$share\zz one.exe"; Copy-Item "$env:WINDIR\System32\charmap.exe" "$share\zz two.exe"
$called = (Get-Item "$share\zz one.exe").VersionInfo.FileDescription.Trim()
Set-Content "$work\Local.txt" 'x'
[Dav]::Start("$work\files", 8099)
$drive = 'ZYXWVUTSRQ'.ToCharArray() | ForEach-Object { "${_}:" } | Where-Object { [IO.DriveInfo]::new($_).DriveType -eq 'NoRootDirectory' } | Select-Object -First 1
$mapped = [Dav]::Map($drive, 'http://localhost:8099/share')
if ($mapped) { "SKIPPED: the drive could not be made (error $mapped)"; exit 2 }
$place = Get-FreePlace; $bare = Px 1300 640
function Write-Settings { [IO.File]::WriteAllText($cfg, (@{ hotkey=@('F24'); holdMs=0; visibleSeconds=2; realIcons=$false; look=@{ fadeMs=0 }; folders=@(
  @{ name='zz NW one'; x=$place.x; y=$place.y; apps=@("$work\Local.txt", "$drive\zz one.exe", '\\localhost@8099\DavWWWRoot\share\zz two.exe') }) } | ConvertTo-Json -Depth 5)) }
function Shown { [In]::At($place.px, $place.py) -eq $app.Id }
function Reveal { [In]::Press(0x87) }
# A folder with the mouse over it stays.
function Gone { [In]::To($bare[0], $bare[1]); $t = [Diagnostics.Stopwatch]::StartNew(); while ((Shown) -and $t.ElapsedMilliseconds -lt 6000) { Start-Sleep -Milliseconds 50 }; Start-Sleep -Milliseconds 200 }
function Names { $e = [Windows.Automation.AutomationElement]::FromHandle((Get-Panel)); $c = New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ClassNameProperty), 'TextBlock'; @($e.FindAll('Descendants', $c) | ForEach-Object { $_.Current.Name }) }
function Kept { @((Config).folders[0].apps).Count -eq 3 }
function Start-Copy { $script:app = Start-Process $exe -ArgumentList "`"$cfg`"" -PassThru; Wait-Started $cfg }
$app = $null
try {
  Show-Desktop
  Write-Settings; Start-Copy; Start-Sleep -Milliseconds 500
  Gone; Reveal; Check 'starts and shows its folder' { Shown }
  [In]::Click($place.px, $place.py, 2); Check 'opens the folder' { Get-Panel }
  Check "the programs on the drive and in the shared folder get their names ($called)" { @((Names) -eq $called).Count -eq 2 } 30000
  Start-Sleep -Milliseconds 300; Shot 'reached'
  [In]::Press(27); Check 'closes it' { -not (Get-Panel) }; Gone

  [Dav]::Hang($true); Start-Sleep -Milliseconds 10500   # its last answer counts for ten seconds
  Reveal; Check 'the server hangs: the hotkey works at once' { Shown } 400
  $before = [Dav]::Asked
  [In]::Click($place.px, $place.py, 2); Check '... the folder opens' { Get-Panel } 700
  Check '... with the names it had' { @((Names) -eq $called).Count -eq 2 } 1500
  Shot 'hanging'
  # A letter in place of an icon would mean that it was forgotten. Look at the pictures.
  $at = Get-App $called; [In]::Click($at[0], $at[1], 2); Start-Sleep -Milliseconds 1300   # it waits for a second, as the server may only be slow
  [In]::Press(27); Check '... after starting one of them the folder closes' { -not (Get-Panel) } 700
  Gone; Reveal; Check '... and the hotkey works' { Shown } 400
  Check '... and it did ask the server' ([Dav]::Asked -gt $before)
  Gone; Stop-App $app
  # In a settings file of its own: while Windows waits for this server, the copy before can take a while to be gone.
  $cfg = "$work\second.json"; Write-Settings
  $t = [Diagnostics.Stopwatch]::StartNew(); Start-Copy; $took = $t.ElapsedMilliseconds
  Check "started while it hangs ($took ms)" ($took -lt 6000)
  Start-Sleep -Milliseconds 500; Gone; Reveal; Check '... the hotkey works' { Shown } 700
  [In]::Click($place.px, $place.py, 2); Check '... the folder opens, with the names of the files' { @((Names) | Where-Object { $_ -in 'zz one', 'zz two', $called }).Count -eq 2 } 1500   # Windows can still know what was in one
  Shot 'never-reached'
  [In]::Press(27); Gone
  Check '... and nothing is dropped from the settings' (Kept)

  [Dav]::Hang($false)
  Check 'the server is back: the names come in when the folder is used again' {
    Reveal; $w = [Diagnostics.Stopwatch]::StartNew(); while (-not (Shown) -and $w.ElapsedMilliseconds -lt 1000) { Start-Sleep -Milliseconds 20 }
    if (-not (Get-Panel)) { [In]::Click($place.px, $place.py, 2); Start-Sleep -Milliseconds 700 }
    $ok = @((Names) -eq $called).Count -eq 2; [In]::Press(27); Gone; $ok } 90000
  Check 'no errors logged' (-not (Test-Path "$work\*.errors.log"))
} finally {
  [Dav]::Hang($false)
  Stop-App $app
  [Dav]::Unmap($drive) | Out-Null
  Restore-Windows
  Get-CimInstance Win32_Process -Filter "Name='zz one.exe' or Name='zz two.exe'" | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
  if (Test-Path "$work\*.errors.log") { Get-Content "$work\*.errors.log" -TotalCount 6 }
  if (-not $wasOn) { Stop-Service WebClient -NoWait -ErrorAction SilentlyContinue }
  "failed: $script:failed; pictures in $work"
}
exit [int]($script:failed -gt 0)
