// Talks to Claude Code, Codex, Gemini CLI or Antigravity CLI, which the user installed and signed in to. Each message starts
// the program once, unseen, with the conversation it should go on with. It writes a line of JSON for each thing that happens.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace NeatWindows
{
    // Ends a program together with all it started, but only when asked to. A program that the AI opened for the user stays.
    class ProcessGroup : IDisposable
    {
        [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr security, string name);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, int code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        IntPtr job = CreateJobObject(IntPtr.Zero, null);

        public void Add(Process p) { lock (this) if (job != IntPtr.Zero) AssignProcessToJobObject(job, p.Handle); }
        public void End() { lock (this) if (job != IntPtr.Zero) TerminateJobObject(job, 1); }
        public void Dispose() { lock (this) { CloseHandle(job); job = IntPtr.Zero; } }
    }

    class ProgramTalker : Talker
    {
        // The conversations that are ours, so that Codex gets no dot for them.
        static readonly HashSet<string> ours = new HashSet<string>();
        public static bool IsOurs(string log) { lock (ours) return ours.Any(o => log.EndsWith(o)); }

        // Of a Claude Code that NeatWindows was started from, but not how the user is signed in. They would give this one
        // another model.
        static void Clean(System.Collections.Specialized.StringDictionary variables)
        {
            if (!variables.ContainsKey("CLAUDECODE")) return;
            foreach (string name in variables.Keys.Cast<string>().Where(n => n.StartsWith("claude", StringComparison.OrdinalIgnoreCase)
                && !Regex.IsMatch(n, "CONFIG_DIR|OAUTH_TOKEN|_USE_|GIT_BASH_PATH|_AUTH$", RegexOptions.IgnoreCase)).ToList()) variables.Remove(name);
        }

        string session = "";

        // Where the program is, or null. Looks at the disk, so not for the window thread.
        public static string Find(Provider p, string given)
        {
            if (!string.IsNullOrWhiteSpace(given)) return File.Exists(given.Trim().Trim('"')) ? given.Trim().Trim('"') : null;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            // Also as it is in the registry now: a program can be installed while this one runs.
            string places = string.Join(";", new[] { Environment.GetEnvironmentVariable("PATH"), Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
                Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine), home + @"\.local\bin",
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + @"\npm", local + @"\" + p.Program + @"\bin", local + @"\Microsoft\WinGet\Links" });
            foreach (string folder in places.Split(';').Select(f => f.Trim().Trim('"')).Where(f => f.Length > 2 && !Network.Away(f)).Distinct(StringComparer.OrdinalIgnoreCase))
                foreach (string end in new[] { ".exe", ".cmd" })
                    try { if (File.Exists(Path.Combine(folder, p.Program + end))) return Path.Combine(folder, p.Program + end); }
                    catch (ArgumentException) { }
            return null;
        }

        // It goes on a command line, so nothing else than what is in the name of a model.
        public static bool GoodName(string name) { return Regex.IsMatch(name, @"^[A-Za-z0-9][A-Za-z0-9._:/@\[\]-]{0,120}$"); }

        string Arguments(Turn t, string aboutFile)
        {
            string model = t.Model.Length == 0 ? "" : " --model " + t.Model;
            bool again = session.Length > 0;
            switch (t.Provider.Id)
            {
                case "claude":
                    // Without the user's own rules and hooks, which are for their projects.
                    return "-p --output-format stream-json --include-partial-messages --verbose --setting-sources \"\" --strict-mcp-config"
                        + (t.Full ? " --permission-mode bypassPermissions" : " --permission-mode dontAsk --tools Read,Glob,Grep,WebSearch,WebFetch --allowedTools Read,Glob,Grep,WebSearch,WebFetch")
                        + " --append-system-prompt-file \"" + aboutFile + "\"" + (t.Effort.Length > 0 ? " --effort " + t.Effort : "") + model + (again ? " --resume " + session : "");
                case "codex":
                    return "exec --json --skip-git-repo-check" + (t.Full ? " --dangerously-bypass-approvals-and-sandbox" : " --sandbox read-only") + (t.Effort.Length > 0 ? " -c model_reasoning_effort=" + t.Effort : "") + model
                        + (again ? " resume " + session + " -" : " -");
                case "gemini":
                    return "--output-format stream-json --skip-trust --approval-mode " + (t.Full ? "yolo" : "plan") + model + (again ? " --resume " + session : "");
                default:
                    return "-p --input-format stream-json --output-format stream-json" + (t.Full ? " --dangerously-skip-permissions" : " --mode default") + model
                        + (again ? " --conversation " + session : "");
            }
        }

        string Input(Turn t)
        {
            // Claude Code is told it in a file. For the others it comes before the first message.
            string said = t.Provider.Id == "claude" || session.Length > 0 ? t.Said : t.About + "\n\nThe user says:\n" + t.Said;
            return t.Provider.Id != "antigravity" ? said
                : new JavaScriptSerializer().Serialize(new Json { { "event", "user" }, { "message", new Json { { "content", said } } } }) + "\n";
        }

        public override void Answer(Turn t)
        {
            // Not on the command line: it is long, and the user can write anything in it.
            string about = t.Provider.Id == "claude" ? Path.Combine(Path.GetTempPath(), "NeatWindows-" + Guid.NewGuid().ToString("N") + ".md") : null;
            try
            {
                if (about != null) File.WriteAllText(about, t.About, new UTF8Encoding(false));
                Ask(t, about);
            }
            finally
            {
                try { if (about != null) File.Delete(about); }
                catch (IOException) { }   // in the temporary folder, which Windows cleans
                catch (UnauthorizedAccessException) { }
            }
        }

        void Ask(Turn t, string about)
        {
            string path = Find(t.Provider, t.Path);
            if (path == null) throw new Exception(t.Provider.Name + " was not found on this PC. See Settings > AI assistant.");
            if (t.Model.Length > 0 && !GoodName(t.Model)) throw new Exception("\"" + t.Model + "\" cannot be the name of a model.");
            bool script = !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            string arguments = Arguments(t, about);
            var start = script ? new ProcessStartInfo("cmd.exe", "/d /s /c \"\"" + path + "\" " + arguments + "\"") : new ProcessStartInfo(path, arguments);
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardOutput = start.RedirectStandardError = start.RedirectStandardInput = true;
            start.StandardOutputEncoding = start.StandardErrorEncoding = Encoding.UTF8;
            start.WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Clean(start.EnvironmentVariables);

            var lines = new ConcurrentQueue<string>();
            var errors = new StringBuilder();
            string wrong = null;
            bool done = false, words = false;
            Action<string> say = t.Words;
            t.Words = s => { words |= s.Trim().Length > 0; say(s); };
            using (var group = new ProcessGroup())
            using (var p = new Process { StartInfo = start })
            {
                p.OutputDataReceived += (o, e) => { if (e.Data != null) lines.Enqueue(e.Data); };
                p.ErrorDataReceived += (o, e) => { if (e.Data != null) lock (errors) if (errors.Length < 20000) errors.AppendLine(e.Data); };
                p.Start();
                group.Add(p);
                t.Cancel = group.End;
                if (t.Stopped) group.End();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                try
                {
                    byte[] said = Encoding.UTF8.GetBytes(Input(t));   // a writer would put a mark before it
                    p.StandardInput.BaseStream.Write(said, 0, said.Length);
                    p.StandardInput.BaseStream.Flush();
                    p.StandardInput.Close();
                }
                catch (IOException) { }   // it ended already, and says why
                // Not until its output is closed: a program that it opened can keep that open for hours.
                int quiet = 0;
                while (!t.Stopped && quiet < (done ? 100 : 40))
                {
                    string line;
                    if (!lines.TryDequeue(out line))
                    {
                        bool ended = p.HasExited;
                        if (done && ended) break;
                        if (done || ended) quiet++;
                        Thread.Sleep(25);
                        continue;
                    }
                    Json m = null;
                    try { m = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(line) as Json; }
                    catch (ArgumentException) { }          // some other words of the program
                    catch (InvalidOperationException) { }
                    if (m != null) wrong = Read(t, m, ref done) ?? wrong;
                }
                if (!t.Stopped && !p.HasExited) try { p.Kill(); } catch (Exception) { }   // only itself, not what it opened
                if (t.Stopped) return;
                if (wrong == null && !done && !words)
                    lock (errors) wrong = errors.ToString().Trim().Length > 0 ? Last(errors.ToString().Trim(), 600) : t.Provider.Name + " gave no answer.";
            }
            if (wrong != null) throw new Exception(wrong + "\nIf you are not signed in to " + t.Provider.Name + ", do that in Settings > AI assistant.");
        }

        static string Last(string text, int most) { return text.Length <= most ? text : "..." + text.Substring(text.Length - most); }

        void Session(string id)
        {
            if (!Regex.IsMatch(id, "^[A-Za-z0-9][A-Za-z0-9_-]{3,80}$")) return;
            session = id;
            lock (ours) ours.Add(id);
        }

        // One thing that happened. Returns what went wrong, or null.
        string Read(Turn t, Json m, ref bool done)
        {
            string type = Str(m, "type");
            Json item;
            switch (t.Provider.Id)
            {
                case "claude":
                    if (Str(m, "parent_tool_use_id").Length > 0) return null;   // of a helper
                    if (type == "system" && Str(m, "subtype") == "init") { Session(Str(m, "session_id")); t.Uses(Str(m, "model")); }
                    else if (type == "stream_event")
                    {
                        Json e = Under(m, "event");
                        if (Str(e, "type") == "content_block_start" && Str(Under(e, "content_block"), "type") == "text") t.Pause();
                        if (Str(Under(e, "delta"), "type") == "text_delta") t.Words(Str(Under(e, "delta"), "text"));
                    }
                    else if (type == "assistant")
                    {
                        foreach (Json c in Each(Under(m, "message"), "content"))
                            if (Str(c, "type") == "tool_use") t.Step(Doing(Str(c, "name"), Under(c, "input")));
                    }
                    else if (type == "result")
                    {
                        done = true;
                        if (Str(m, "is_error") != "True") return null;
                        string why = Str(m, "result");
                        object all;
                        if (why.Length == 0 && m.TryGetValue("errors", out all) && all is IEnumerable) why = string.Join("\n", ((IEnumerable)all).Cast<object>().Select(o => "" + o).ToArray());
                        return why.Length > 0 ? why : "Claude Code stopped: " + Str(m, "subtype");
                    }
                    return null;
                case "codex":
                    item = Under(m, "item");
                    string kind = Str(item, "type");
                    if (type == "thread.started") Session(Str(m, "thread_id"));
                    else if (type == "item.started" && kind == "command_execution") t.Step(Doing("Runs", new Json { { "command", Str(item, "command") } }));
                    else if (type == "item.completed" && kind == "agent_message") { t.Pause(); t.Words(Str(item, "text")); }
                    else if (type == "item.completed" && kind == "file_change") foreach (Json c in Each(item, "changes")) t.Step(Doing(Str(c, "kind"), new Json { { "path", Str(c, "path") } }));
                    else if (type == "item.completed" && kind == "web_search") t.Step(Doing("Searches", new Json { { "query", Str(item, "query") } }));
                    else if (type == "item.completed" && kind == "mcp_tool_call") t.Step(Doing(Str(item, "tool"), null));
                    else if (type == "turn.completed") done = true;
                    else if (type == "turn.failed") { done = true; return Str(Under(m, "error"), "message"); }
                    return null;   // an "error" can be one that it tries again after; the last one comes in turn.failed
                case "gemini":
                    if (type == "init") { Session(Str(m, "session_id")); t.Uses(Str(m, "model")); }
                    else if (type == "message" && Str(m, "role") == "assistant") t.Words(Str(m, "content"));
                    else if (type == "tool_use") t.Step(Doing(Str(m, "tool_name"), Under(m, "parameters")));
                    else if (type == "error" && Str(m, "severity") == "error") return Str(m, "message");
                    else if (type == "result") { done = true; if (Str(m, "status") == "error") return Str(Under(m, "error"), "message"); }
                    return null;
                default:
                    string happened = Str(m, "event");
                    if (happened == "init") { Session(Str(m, "conversation_id")); if (Str(Under(m, "init"), "model").Length > 0) t.Uses(Str(Under(m, "init"), "model")); }
                    else if (happened == "step_update")
                    {
                        Json s = Under(m, "step_update");
                        if (Str(s, "step_type") == "agent_response") t.Words(Str(s, "text_delta"));
                        else if (Str(s, "step_type") == "tool" && Str(s, "state") == "DONE") t.Step(Doing(Str(s, "tool_name"), Under(Under(s, "tool_info"), "parameters")));
                    }
                    else if (happened == "result")
                    {
                        done = true;
                        if (Str(Under(m, "result"), "status") != "SUCCESS") return Str(Under(m, "result"), "error");
                    }
                    return null;
            }
        }

        // A line such as "Read: C:\notes.txt" from the name of a tool and what it was given.
        public static string Doing(string tool, Json given)
        {
            string what = "";
            foreach (string key in new[] { "command", "CommandLine", "query", "url", "address", "file_path", "path", "pattern", "description" })
                if ((what = Str(given, key)).Length > 0) break;
            what = Regex.Replace(what, @"\s+", " ").Trim();
            if (what.Length > 300) what = what.Substring(0, 300) + "...";
            return what.Length == 0 ? tool : tool + ": " + what;
        }

        public static Json Under(Json m, string key)
        {
            object o;
            return m != null && m.TryGetValue(key, out o) ? o as Json : null;
        }

        public static string Str(Json m, string key)
        {
            object o;
            return m != null && m.TryGetValue(key, out o) && o != null ? o.ToString() : "";
        }

        public static List<Json> Each(Json m, string key)
        {
            object o;
            return m != null && m.TryGetValue(key, out o) && o is IEnumerable ? ((IEnumerable)o).OfType<Json>().ToList() : new List<Json>();
        }
    }
}
