// Talks to an AI over the internet, or to one on this PC, with the user's own key: the Messages API of Claude, or the
// "chat completions" that OpenAI, Google, OpenRouter, Ollama and many others have. The AI asks for things to be done, and
// they are done here: reading a file or a web page, and with full access a PowerShell command.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace NeatWindows
{
    class ApiTalker : Talker
    {
        const int MostText = 30000;                // characters of one result
        const int MostRounds = 100;
        const int CommandTime = 15 * 60000;        // milliseconds

        readonly List<object> messages = new List<object>();
        bool claude;
        string stopped;                            // the last question, if it was stopped: its messages are gone

        public override void Answer(Turn t)
        {
            claude = t.Provider.Id == "anthropic";
            string key = AssistantKeys.Get(t.Provider.Id);
            int before = messages.Count;
            if (before == 0 && !claude) messages.Add(new Json { { "role", "system" }, { "content", t.About } });
            messages.Add(new Json { { "role", "user" }, { "content", stopped == null ? t.Said
                : "(Before this I asked the following, and stopped you while you worked on it: " + stopped + ")\n\n" + t.Said } });
            bool good = false;
            try
            {
                for (int round = 0; ; round++)
                {
                    if (t.Stopped) return;
                    if (round == MostRounds) throw new Exception("Stopped after " + MostRounds + " steps. Say \"go on\" to continue.");
                    t.Pause();
                    if (claude ? AskClaude(t, key) : AskOther(t, key)) break;
                }
                good = !t.Stopped;
            }
            // A question without its answer would make the next one fail.
            finally
            {
                if (!good) messages.RemoveRange(before, messages.Count - before);
                stopped = t.Stopped ? t.Said : null;
            }
        }

        // ---- The two ways of asking. True when the answer is complete.

        // Those that can refuse, and then let another model of Claude answer.
        static readonly string[] WithFallback = { "claude-fable-5-2", "claude-fable-5-1", "claude-opus-5-6", "claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-6", "claude-sonnet-5-5" };

        bool AskClaude(Turn t, string key)
        {
            var tools = Tools(t.Full).Select(x => (object)new Json { { "name", x.Name }, { "description", x.Explain }, { "input_schema", x.Schema } }).ToList();
            bool old = Regex.IsMatch(t.Model, "-(3|4)-[0-5](-|$)|claude-3|(opus|sonnet)-4-20");
            tools.Add(new Json { { "type", old ? "web_search_20250305" : "web_search_20260318" }, { "name", "web_search" } });
            var body = new Json
            {
                { "model", t.Model }, { "max_tokens", 16000 }, { "system", t.About }, { "tools", tools }, { "messages", messages },
                { "cache_control", new Json { { "type", "ephemeral" } } }
            };
            bool fallback = WithFallback.Contains(t.Model);
            if (t.Effort.Length > 0 && (fallback || t.Model == "claude-haiku-5-5")) body["output_config"] = new Json { { "effort", t.Effort } };
            if (fallback) body["fallbacks"] = "default";
            Json m = Call(t, t.Address + "/messages", key, body, fallback);
            t.Uses(ProgramTalker.Str(m, "model"));
            string stop = ProgramTalker.Str(m, "stop_reason");
            var content = ProgramTalker.Each(m, "content");
            if (stop == "refusal") throw new Exception("Claude declined to answer this.");
            messages.Add(new Json { { "role", "assistant" }, { "content", m["content"] } });   // unchanged, as Claude wants it back
            var results = new List<object>();
            foreach (Json c in content)
            {
                string type = ProgramTalker.Str(c, "type");
                if (type == "text") t.Words(ProgramTalker.Str(c, "text"));
                else if (type == "server_tool_use") t.Step(ProgramTalker.Doing(ProgramTalker.Str(c, "name"), ProgramTalker.Under(c, "input")));
                else if (type == "tool_use")
                {
                    bool bad = stop != "tool_use";   // cut off in the middle, so it is not complete
                    string result = bad ? "Not done: the request was cut off." : Do(t, ProgramTalker.Str(c, "name"), ProgramTalker.Under(c, "input"), out bad);
                    results.Add(new Json { { "type", "tool_result" }, { "tool_use_id", ProgramTalker.Str(c, "id") }, { "content", result }, { "is_error", bad } });
                }
            }
            if (results.Count > 0) messages.Add(new Json { { "role", "user" }, { "content", results } });
            else if (stop == "max_tokens") t.Words("\n(The answer was too long and is cut off here.)");
            return results.Count == 0 && stop != "pause_turn";
        }

        bool AskOther(Turn t, string key)
        {
            var tools = Tools(t.Full).Select(x => new Json { { "type", "function" }, { "function", new Json { { "name", x.Name }, { "description", x.Explain }, { "parameters", x.Schema } } } }).ToList();
            Json m = Call(t, t.Address.TrimEnd('/') + "/chat/completions", key, new Json { { "model", t.Model }, { "messages", messages }, { "tools", tools } }, false);
            Json choice = ProgramTalker.Each(m, "choices").FirstOrDefault(), said = ProgramTalker.Under(choice, "message");
            if (said == null) throw new Exception("The answer could not be read. Is this the right address, and does the model take part in chats?");
            t.Uses(ProgramTalker.Str(m, "model"));
            messages.Add(said);   // unchanged: some put notes for themselves in it
            t.Words(ProgramTalker.Str(said, "content"));
            var calls = ProgramTalker.Each(said, "tool_calls");
            foreach (Json c in calls)
            {
                Json f = ProgramTalker.Under(c, "function"), given = null;
                try { given = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(ProgramTalker.Str(f, "arguments")) as Json; }
                catch (Exception) { }
                bool bad;
                string result = given == null ? "Not done: the arguments were not valid JSON." : Do(t, ProgramTalker.Str(f, "name"), given, out bad);
                messages.Add(new Json { { "role", "tool" }, { "tool_call_id", ProgramTalker.Str(c, "id") }, { "content", result } });
            }
            if (calls.Count == 0 && ProgramTalker.Str(choice, "finish_reason") == "length") t.Words("\n(The answer was too long and is cut off here.)");
            return calls.Count == 0;
        }

        // The names of the models that can be chosen. Waits for the server.
        public static List<string> Models(Provider p, string address)
        {
            var m = Read(Request(address.TrimEnd('/') + "/models" + (p.Id == "anthropic" ? "?limit=100" : ""), p.Id == "anthropic", AssistantKeys.Get(p.Id), false));
            return ProgramTalker.Each(m, "data").Select(d => Regex.Replace(ProgramTalker.Str(d, "id"), "^models/", "")).Where(ProgramTalker.GoodName)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        static HttpWebRequest Request(string address, bool claude, string key, bool fallback)
        {
            Uri to;
            if (!Uri.TryCreate(address, UriKind.Absolute, out to) || to.Scheme != "https" && to.Scheme != "http") throw new Exception("The address of the API is not complete. It starts with https://");
            if (to.Scheme == "http" && !to.IsLoopback && key.Length > 0) throw new Exception("The key is not sent to an address with http://, because others could read it on the way. Use https://");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(to);
            r.UserAgent = "NeatWindows";
            r.Timeout = r.ReadWriteTimeout = 10 * 60000;
            r.AllowAutoRedirect = false;   // the key goes to this address only
            if (claude)
            {
                r.Headers["x-api-key"] = key;
                r.Headers["anthropic-version"] = "2026-10-21";
                if (fallback) r.Headers["anthropic-beta"] = "server-side-fallback-2026-07-01";
            }
            else if (key.Length > 0) r.Headers["Authorization"] = "Bearer " + key;
            return r;
        }

        static Json Call(Turn t, string address, string key, Json body, bool fallback)
        {
            HttpWebRequest r = Request(address, t.Provider.Id == "anthropic", key, fallback);
            r.Method = "POST";
            r.ContentType = "application/json";
            byte[] text = Encoding.UTF8.GetBytes(new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }.Serialize(body));
            t.Cancel = r.Abort;
            if (t.Stopped) throw new Exception("Stopped");
            return Read(r, text);
        }

        static Json Read(HttpWebRequest r, byte[] body = null)
        {
            try
            {
                if (body != null) using (Stream s = r.GetRequestStream()) s.Write(body, 0, body.Length);
                using (WebResponse a = r.GetResponse())
                using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
                {
                    var m = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 200 }.DeserializeObject(s.ReadToEnd()) as Json;
                    if (m == null) throw new Exception("The answer could not be read. Is this the right address?");
                    return m;
                }
            }
            catch (WebException ex)
            {
                var a = ex.Response as HttpWebResponse;
                if (a == null) throw new Exception(r.RequestUri.Host + " cannot be reached: " + ex.Message);
                string why = "";
                try
                {
                    using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8)) why = s.ReadToEnd();
                    object m = new JavaScriptSerializer().DeserializeObject(why);
                    if (m is object[]) m = ((object[])m).FirstOrDefault();   // as Google does
                    string message = ProgramTalker.Str(ProgramTalker.Under(m as Json, "error"), "message");
                    if (message.Length > 0) why = message;
                }
                catch (Exception) { }
                int code = (int)a.StatusCode;
                throw new Exception((code == 401 || code == 403 ? "The key is missing or not accepted. " : code == 429 ? "Too many requests, or no credit left. " : "The server says " + code + ". ")
                    + (why.Length > 500 ? why.Substring(0, 500) : why));
            }
            catch (ArgumentException) { throw new Exception("The answer could not be read. Is this the right address?"); }
        }

        // ---- What it can do here

        class Tool { public string Name, Explain; public Json Schema; }

        static Tool Make(string name, string explain, string argument, string about)
        {
            return new Tool { Name = name, Explain = explain, Schema = new Json { { "type", "object" }, { "required", new[] { argument } },
                { "properties", new Json { { argument, new Json { { "type", "string" }, { "description", about } } } } } } };
        }

        static IEnumerable<Tool> Tools(bool full)
        {
            yield return Make("read_file", "Reads a text file on this PC, or lists what is in a folder.", "path", "The full path, such as C:\\Users");
            yield return Make("read_web_page", "Reads the text of a web page. To search the web, read https://html.duckduckgo.com/html/?q= followed by the words.", "url", "Starts with https://");
            if (full) yield return Make("powershell", "Runs a command in Windows PowerShell 5.1 on this PC, unseen and without a way to answer questions, for at most 15 minutes. "
                + "Use it to look into problems, and to download, install, update or change things.", "command", "The command");
        }

        string Do(Turn t, string tool, Json given, out bool bad)
        {
            bad = true;
            if (t.Stopped) return "Stopped by the user.";
            t.Step(ProgramTalker.Doing(tool == "powershell" ? "Runs" : tool == "read_file" ? "Reads" : tool == "read_web_page" ? "Opens" : tool, given));
            try
            {
                string result;
                if (tool == "read_file") result = ReadFile(ProgramTalker.Str(given, "path"));
                else if (tool == "read_web_page") result = ReadPage(t, ProgramTalker.Str(given, "url"));
                else if (tool == "powershell" && t.Full) result = Run(t, ProgramTalker.Str(given, "command"));
                else return "There is no such tool.";
                bad = false;
                return result.Length == 0 ? "(nothing)" : result;
            }
            catch (Exception ex) { return "Failed: " + ex.Message; }
        }

        static string Cut(string text)
        {
            return text.Length <= MostText ? text : text.Substring(0, MostText / 2) + "\n[... " + (text.Length - MostText) + " characters left out ...]\n" + text.Substring(text.Length - MostText / 2);
        }

        static string ReadFile(string path)
        {
            path = Environment.ExpandEnvironmentVariables(path);
            if (Directory.Exists(path))
                return Cut(string.Join("\n", new DirectoryInfo(path).EnumerateFileSystemInfos().Take(1000)
                    .Select(f => f.Name + (f is DirectoryInfo ? "\\" : "   " + ((FileInfo)f).Length + " bytes") + "   " + f.LastWriteTime.ToString("yyyy-MM-dd HH:mm")).ToArray()));
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var s = new StreamReader(file, Encoding.Default, true))
            {
                var some = new char[2000000];
                int n = s.ReadBlock(some, 0, some.Length);
                string text = new string(some, 0, n);
                if (text.IndexOf('\0') >= 0) throw new Exception("This is not a text file.");
                return Cut(text);
            }
        }

        static string ReadPage(Turn t, string url)
        {
            Uri to;
            if (!Uri.TryCreate(url, UriKind.Absolute, out to) || to.Scheme != "https" && to.Scheme != "http") throw new Exception("Not a web address.");
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(to);
            r.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) NeatWindows";
            r.Timeout = r.ReadWriteTimeout = 30000;
            r.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            t.Cancel = r.Abort;
            using (var a = (HttpWebResponse)r.GetResponse())
            using (var s = new StreamReader(a.GetResponseStream(), Encoding.UTF8))
            {
                var some = new char[3000000];
                string text = new string(some, 0, s.ReadBlock(some, 0, some.Length));
                if (!a.ContentType.Contains("html")) return Cut(text);
                text = Regex.Replace(text, @"<(script|style|svg|noscript)\b.*?</\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                text = Regex.Replace(text, @"<a\b[^>]*?href=[""']([^""'#][^""']*)[""'][^>]*>(.*?)</a>", "$2 [$1]", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                text = Regex.Replace(text, @"<(br|p|div|li|tr|h\d)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
                text = WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", " "));
                return Cut(Regex.Replace(Regex.Replace(text, @"[ \t\r]+", " "), @"\s*\n\s*", "\n").Trim());
            }
        }

        static string Run(Turn t, string command)
        {
            string code = "$ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[Text.Encoding]::UTF8;\n" + command;
            string coded = Convert.ToBase64String(Encoding.Unicode.GetBytes(code));
            if (coded.Length > 30000) throw new Exception("The command is too long. Write a script file in parts and run that.");
            var start = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -OutputFormat Text -EncodedCommand " + coded)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            };
            var output = new StringBuilder();
            DataReceivedEventHandler came = (o, e) => { if (e.Data != null) lock (output) if (output.Length < 2000000) output.AppendLine(e.Data); };
            using (var group = new ProcessGroup())
            using (var p = new Process { StartInfo = start })
            {
                p.OutputDataReceived += came;
                p.ErrorDataReceived += came;
                p.Start();
                group.Add(p);
                t.Cancel = group.End;
                if (t.Stopped) group.End();
                p.StandardInput.Close();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                bool ended = p.WaitForExit(CommandTime);
                if (!ended) group.End();
                Thread.Sleep(200);   // the last lines. Not until the output is closed: a program that it opened can keep it open
                lock (output) return Cut(output.ToString().Trim()) + (ended ? p.ExitCode == 0 ? "" : "\n(exit code " + p.ExitCode + ")" : "\n(ended after 15 minutes)");
            }
        }
    }
}
