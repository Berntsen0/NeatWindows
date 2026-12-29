// When Claude Code or Codex finishes, or waits for the user. Claude Code tells it through its hooks,
// which run "NeatWindows.exe --agent claude"; that leaves one small file per session. Codex has no free
// hook for this (its "notify" setting is taken by its own tools), so its session logs are followed
// instead. No prompt or answer is kept: only the session, the state and the folder's name.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace NeatWindows
{
    class AgentNote
    {
        public string Tool, Session, Where = "";   // Tool: "claude" or "codex"
        public bool Waiting;                       // for an answer; else it has finished
        public DateTime Time;                      // universal
    }

    static class AgentSignals
    {
        static readonly string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeatWindows", "agents");

        // ---- The side that Claude Code's hooks run -------------------------------------------

        // Reads the hook's description of what happened. Never fails: a hook must not disturb Claude.
        public static void Hook(string tool)
        {
            try
            {
                Json m;
                using (var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
                    m = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Json>(input.ReadToEnd());
                string session = Clean(Str(m, "session_id"));
                if (session.Length == 0) return;
                string file = Path.Combine(Folder, Clean(tool) + "-" + session + ".txt");
                string what = Str(m, "hook_event_name"), called = Str(m, "tool_name");
                bool question = called == "AskUserQuestion" || called == "ExitPlanMode";
                if (what == "Stop") Write(file, "done", Str(m, "cwd"), "");
                else if (what == "PermissionRequest" || (what == "PreToolUse" && question)
                    || (what == "Notification" && (Str(m, "notification_type") == "permission_prompt" || Str(m, "notification_type") == "elicitation_dialog")))
                {
                    // A notification does not name the tool, so it must not replace one that does.
                    if (called.Length > 0 || !Waits(file)) Write(file, "input", Str(m, "cwd"), called);
                }
                else if (what == "UserPromptSubmit" || what == "SessionEnd") File.Delete(file);
                // The tool that was waited for ran, so it has been answered. Others may run meanwhile.
                else if (what == "PostToolUse" && Waits(file))
                {
                    string[] lines = File.ReadAllText(file).Split('\n');
                    if (lines.Length < 3 || lines[2].Length == 0 || lines[2] == called) File.Delete(file);
                }
            }
            catch (Exception) { }
        }

        static bool Waits(string file) { return File.Exists(file) && File.ReadAllText(file).StartsWith("input"); }

        static void Write(string file, string state, string cwd, string tool)
        {
            Directory.CreateDirectory(Folder);
            string where = "";
            try { where = Path.GetFileName(cwd.TrimEnd('\\', '/')); }
            catch (ArgumentException) { }
            File.WriteAllText(file, state + "\n" + where + "\n" + Clean(tool));
        }

        static string Clean(string name) { return new string(name.Where(c => char.IsLetterOrDigit(c) || c == '-' || c == '_').Take(80).ToArray()); }

        static string Str(Json m, string key)
        {
            object o;
            return m != null && m.TryGetValue(key, out o) && o != null ? o.ToString() : "";
        }

        // ---- The side that shows them ----------------------------------------------------------

        // Old files are dropped, so that a session that was closed does not stay for ever.
        public static List<AgentNote> Read()
        {
            var notes = new List<AgentNote>();
            try
            {
                if (!Directory.Exists(Folder)) return notes;
                foreach (string file in Directory.GetFiles(Folder, "*.txt"))
                    try
                    {
                        DateTime time = File.GetLastWriteTimeUtc(file);
                        if (DateTime.UtcNow - time > TimeSpan.FromHours(12)) { File.Delete(file); continue; }
                        string[] lines = File.ReadAllText(file).Split('\n');
                        string name = Path.GetFileNameWithoutExtension(file);
                        int dash = name.IndexOf('-');
                        notes.Add(new AgentNote
                        {
                            Tool = name.Substring(0, dash), Session = name.Substring(dash + 1),
                            Waiting = lines[0] == "input", Where = lines.Length > 1 ? lines[1] : "", Time = time
                        });
                    }
                    catch (Exception) { }   // being written: the next time
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return notes;
        }

        public static void Forget(AgentNote n)
        {
            if (n.Tool == "codex") Codex.Remove(n.Session);
            else
                try { File.Delete(Path.Combine(Folder, n.Tool + "-" + n.Session + ".txt")); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }

        // ---- Codex ------------------------------------------------------------------------------

        class Log
        {
            public long Read;         // bytes already looked at
            public bool Ignore;       // a helper's own session
            public bool Checked;
            public string Where = "";
            public DateTime Grew;     // when it last did, as far as was seen
        }

        static readonly Dictionary<string, Log> logs = new Dictionary<string, Log>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, AgentNote> Codex = new Dictionary<string, AgentNote>();
        static bool started;
        static DateTime searched;     // when all folders were last gone through

        // Looks at what Codex has written since the last time, and returns what is waiting from it. Going through
        // every folder and opening every log takes longer the more there are, and this runs on the window thread
        // every second. So that is done every ten seconds, and in between only the logs in use are followed.
        public static List<AgentNote> ReadCodex()
        {
            DateTime now = DateTime.UtcNow;
            if (now - searched < TimeSpan.FromSeconds(10) && now >= searched)
            {
                foreach (var log in logs.Where(l => now - l.Value.Grew < TimeSpan.FromMinutes(10)).ToList()) TryFollow(log.Key, log.Value, false);
                return Codex.Values.ToList();
            }
            searched = now;
            string home = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
            string sessions = Path.Combine(home, "sessions");
            try
            {
                if (Directory.Exists(sessions))
                    foreach (var file in new DirectoryInfo(sessions).EnumerateFiles("*.jsonl", SearchOption.AllDirectories))
                    {
                        Log log;
                        bool known = logs.TryGetValue(file.FullName, out log);
                        // The listed size and time can be old while a file is open, so recent ones are all opened.
                        if (DateTime.UtcNow - file.LastWriteTimeUtc > TimeSpan.FromDays(14)) continue;
                        if (!known) logs[file.FullName] = log = new Log { Grew = file.LastWriteTimeUtc };
                        TryFollow(file.FullName, log, !known && !started);
                    }
                started = true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return Codex.Values.ToList();
        }

        static void TryFollow(string path, Log log, bool old)
        {
            try { Follow(path, log, old); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void Follow(string path, Log log, bool old)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (!log.Checked)
                {
                    string first = new StreamReader(stream, Encoding.UTF8).ReadLine();
                    Json head = Parse(first);
                    if (head == null) return;   // not written yet
                    Json about = Under(head, "payload");
                    string from = Str(about, "thread_source");
                    log.Ignore = from.Length > 0 && from != "user";
                    string cwd = Str(about, "cwd").TrimEnd('\\', '/');
                    log.Where = cwd.Substring(cwd.LastIndexOfAny(new[] { '\\', '/' }) + 1);
                    log.Checked = true;
                }
                if (old) { log.Read = stream.Length; return; }   // from before NeatWindows started
                if (stream.Length <= log.Read) return;
                log.Grew = DateTime.UtcNow;
                stream.Position = log.Read;
                var bytes = new byte[Math.Min(stream.Length - log.Read, 8 * 1024 * 1024)];
                int got = 0, n;
                while (got < bytes.Length && (n = stream.Read(bytes, got, bytes.Length - got)) > 0) got += n;
                // Only whole lines: the rest is read when it is finished.
                int end = Array.LastIndexOf(bytes, (byte)'\n', got - 1) + 1;
                if (end == 0) { if (got >= 8 * 1024 * 1024) log.Read += got; return; }
                log.Read += end;
                string session = Path.GetFileNameWithoutExtension(path);
                if (log.Ignore || ProgramTalker.IsOurs(session)) return;   // its answers show in our own assistant
                foreach (string line in Encoding.UTF8.GetString(bytes, 0, end).Split('\n'))
                {
                    // Cheap test first: most lines are long and of no interest.
                    if (line.IndexOf("task_", StringComparison.Ordinal) < 0 && line.IndexOf("turn_aborted", StringComparison.Ordinal) < 0
                        && line.IndexOf("request_user_input", StringComparison.Ordinal) < 0 && line.IndexOf("user_message", StringComparison.Ordinal) < 0) continue;
                    Json m = Parse(line), payload = Under(m, "payload");
                    string kind = Str(m, "type"), what = Str(payload, "type");
                    if (kind == "event_msg" && (what == "task_started" || what == "turn_aborted" || what == "user_message"))
                        Codex.Remove(session);
                    // The answer to a question that did not stop the turn comes as a message of its own.
                    else if (kind == "response_item" && what == "message" && Str(payload, "role") == "user" && line.Contains("question_reply"))
                        Codex.Remove(session);
                    else if (kind == "event_msg" && what == "task_complete")
                    {
                        // A question that is still open counts for more than the end of the turn.
                        if (!Codex.ContainsKey(session)) Add(session, log.Where, false);
                    }
                    else if (kind == "response_item" && what == "function_call" && Str(payload, "name").StartsWith("request_user_input"))
                        Add(session, log.Where, true);
                }
            }
        }

        static void Add(string session, string where, bool waiting)
        {
            Codex[session] = new AgentNote { Tool = "codex", Session = session, Where = where, Waiting = waiting, Time = DateTime.UtcNow };
        }

        static Json Parse(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Json>(line); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        static Json Under(Json m, string key)
        {
            object o;
            return m != null && m.TryGetValue(key, out o) ? o as Json : null;
        }
    }
}
