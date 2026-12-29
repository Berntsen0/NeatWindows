// Talks to the Discord app running on this PC, over its local connection (RPC), with an application
// the user has registered. So messages and calls are seen also when Discord sends no notification,
// as with Do Not Disturb. Only the chosen direct messages are listened to. No message is saved; the
// sign-in is, encrypted for this Windows user.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json = System.Collections.Generic.Dictionary<string, object>;

namespace NeatWindows
{
    enum DiscordState { Connecting, NoDiscord, NeedsSignIn, SigningIn, Connected, Failed }

    // One chosen direct message, or group.
    class DiscordPerson
    {
        public string Channel, Name = "", Text = "", Problem;
        public int Unread;
        public bool Calling;
        public DateTime Last;
    }

    // Everything public is safe to call from the window thread.
    static class Discord
    {
        class Talk
        {
            public string Name = "", Text = "", Problem;
            public int Unread;
            public DateTime Last;
            public bool Answered, Listening;
            public readonly HashSet<string> Voices = new HashSet<string>();   // who is in the call
        }

        static readonly object gate = new object();
        static readonly Dictionary<string, Talk> talks = new Dictionary<string, Talk>();
        static readonly HashSet<string> dropped = new HashSet<string>();   // still listened to, but no longer wanted
        static string app = "", self = "", failure = "", refused = "";
        static DiscordState state = DiscordState.Connecting;
        static bool signIn;
        static Thread thread;
        static Stream pipe;
        static Task<int> reading;
        static readonly byte[] chunk = new byte[65536];
        static readonly List<byte> received = new List<byte>();

        public static DiscordState State { get { lock (gate) return state; } }
        public static string Failure { get { lock (gate) return failure; } }
        // Why the last try to sign in did not work, or empty. Kept while the next try is offered.
        public static string Refused { get { lock (gate) return refused; } }
        public static void SignIn() { lock (gate) { signIn = true; refused = ""; } }

        // Starts listening, if not already, to these direct messages.
        public static void Listen(string appId, IEnumerable<string> channels)
        {
            lock (gate)
            {
                app = appId;
                foreach (string c in channels)
                    if (!talks.ContainsKey(c)) talks[c] = new Talk();
                if (thread != null) return;
                thread = new Thread(Run) { IsBackground = true, Name = "Discord" };
                thread.Start();
            }
        }

        // Stops listening to all others. Discord allows only ten, so somebody who was removed must not count.
        public static void Keep(HashSet<string> channels)
        {
            lock (gate)
                foreach (string c in talks.Keys.Where(c => !channels.Contains(c)).ToList())
                {
                    if (talks[c].Listening) dropped.Add(c);
                    talks.Remove(c);
                }
        }

        // One entry of a list as Chosen reads it. The name can have none of the signs that divide the list.
        public static string Entry(string channel, string name)
        {
            name = Regex.Replace(name, "[,;=\r\n]", " ").Trim();
            return (name.Length > 0 ? name + " = " : "") + "https://discord.com/channels/@me/" + channel;
        }

        // The library with the people of this list in it too. With rename, a name in the list replaces the one it had.
        public static string Remember(string library, string list, bool rename)
        {
            var all = Chosen(library);
            foreach (var c in Chosen(list))
            {
                int at = all.FindIndex(a => a.Key == c.Key);
                if (at < 0) all.Add(c);
                else if (c.Value.Length > 0 && (rename || all[at].Value.Length == 0)) all[at] = c;
            }
            return string.Join(", ", all.Select(a => Entry(a.Key, a.Value)).ToArray());
        }

        // "Alex = link to the DM, Sam = 1234..." to channel and name; the name may be left out.
        public static List<KeyValuePair<string, string>> Chosen(string list)
        {
            var chosen = new List<KeyValuePair<string, string>>();
            foreach (string item in (list ?? "").Split(',', ';', '\n'))
            {
                int eq = item.IndexOf('=');
                string name = eq < 0 ? "" : item.Substring(0, eq).Trim();
                Match m = Regex.Match(item.Substring(eq + 1).Trim(), @"^(?:\S*/channels/@me/)?(\d{15,22})(?:/\d+)?/?$");
                if (m.Success && chosen.All(c => c.Key != m.Groups[1].Value))
                    chosen.Add(new KeyValuePair<string, string>(m.Groups[1].Value, name));
            }
            return chosen;
        }

        // What is waiting from the chosen ones: callers first, then the newest.
        public static List<DiscordPerson> Waiting(List<KeyValuePair<string, string>> chosen)
        {
            var people = new List<DiscordPerson>();
            lock (gate)
                foreach (var c in chosen)
                {
                    Talk t;
                    if (!talks.TryGetValue(c.Key, out t)) continue;
                    var p = new DiscordPerson
                    {
                        Channel = c.Key, Name = c.Value.Length > 0 ? c.Value : t.Name.Length > 0 ? t.Name : "Direct message",
                        Text = t.Text, Unread = t.Unread, Last = t.Last, Problem = t.Problem,
                        Calling = !t.Answered && t.Voices.Any(v => v != self)
                    };
                    if (p.Unread > 0 || p.Calling || p.Problem != null) people.Add(p);
                }
            return people.OrderByDescending(p => p.Calling).ThenByDescending(p => p.Last).ToList();
        }

        public static void Seen(string channel)
        {
            lock (gate)
            {
                Talk t;
                if (!talks.TryGetValue(channel, out t)) return;
                t.Unread = 0;
                if (t.Voices.Count > 0) t.Answered = true;   // the call has been noticed
            }
        }

        // ---- The connection, all on its own thread -----------------------------------------

        static void Run()
        {
            while (true)
            {
                try { Session(); }
                catch (Exception ex)
                {
                    lock (gate)
                    {
                        if (state == DiscordState.SigningIn) refused = ex.Message;
                        if (state != DiscordState.NoDiscord) { state = DiscordState.Failed; failure = ex.Message; }
                    }
                }
                if (pipe != null) pipe.Dispose();
                pipe = null;
                Thread.Sleep(10000);
            }
        }

        static void Set(DiscordState to) { lock (gate) state = to; }

        static void Session()
        {
            string id;
            lock (gate)
            {
                id = app;
                dropped.Clear();
                foreach (Talk t in talks.Values) { t.Listening = false; t.Voices.Clear(); }
            }
            Connect();
            lock (gate) if (state == DiscordState.NoDiscord) state = DiscordState.Connecting;
            reading = null;
            received.Clear();
            Send(0, new Json { { "v", 1 }, { "client_id", id } });
            Next(10000, true);
            SignInTo(id);
            lock (gate) { state = DiscordState.Connected; refused = ""; }
            while (true)
            {
                List<string> added, gone;
                lock (gate)
                {
                    if (app != id) return;
                    gone = dropped.ToList();
                    dropped.Clear();
                    added = talks.Where(t => !t.Value.Listening).Select(t => t.Key).ToList();
                    foreach (string c in added) talks[c].Listening = true;
                }
                foreach (string c in gone) Unsubscribe(c);
                foreach (string c in added) Subscribe(c);
                Json m = Next(500, false);
                if (m != null) Handle(m);
                if (voicesStale) { voicesStale = false; Voices(); }
            }
        }

        static void Connect()
        {
            for (int i = 0; i < 10; i++)
            {
                var p = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.Asynchronous);
                try { p.Connect(100); pipe = p; return; }
                catch (Exception) { p.Dispose(); }
            }
            Set(DiscordState.NoDiscord);
            throw new IOException("Discord is not running.");
        }

        static void Send(int op, object body)
        {
            byte[] text = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(body));
            byte[] all = BitConverter.GetBytes(op).Concat(BitConverter.GetBytes(text.Length)).Concat(text).ToArray();
            pipe.Write(all, 0, all.Length);
            pipe.Flush();
        }

        // The next message, or null if none came in time.
        static Json Next(int ms, bool must)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                if (received.Count >= 8)
                {
                    byte[] head = received.GetRange(0, 8).ToArray();
                    int op = BitConverter.ToInt32(head, 0), length = BitConverter.ToInt32(head, 4);
                    if (length < 0 || length > 16000000) throw new IOException("Discord sent something unreadable.");
                    if (received.Count >= 8 + length)
                    {
                        string text = Encoding.UTF8.GetString(received.GetRange(8, length).ToArray());
                        received.RemoveRange(0, 8 + length);
                        var m = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Json>(text);
                        if (op == 2) throw new IOException("Discord refused: " + Str(m, "message"));
                        if (op == 3) { Send(4, m); continue; }
                        return m;
                    }
                }
                if (reading == null) reading = pipe.ReadAsync(chunk, 0, chunk.Length);
                if (!reading.Wait(Math.Max(1, ms - (int)clock.ElapsedMilliseconds)))
                {
                    if (must) throw new TimeoutException("Discord did not answer.");
                    return null;
                }
                int got = reading.Result;
                reading = null;
                if (got == 0) throw new IOException("Discord closed the connection.");
                received.AddRange(chunk.Take(got));
            }
        }

        static Json Ask(string command, object args, string evt = null, int ms = 10000)
        {
            string nonce = Guid.NewGuid().ToString();
            var body = new Json { { "cmd", command }, { "args", args }, { "nonce", nonce } };
            if (evt != null) body["evt"] = evt;
            Send(1, body);
            while (true)
            {
                Json m = Next(ms, true);
                if (Str(m, "nonce") == nonce) return m;
                Handle(m);
            }
        }

        static Json Under(Json m, string key)
        {
            object o;
            return m != null && m.TryGetValue(key, out o) ? o as Json : null;
        }

        static string Str(Json m, string key)
        {
            object o;
            return m != null && m.TryGetValue(key, out o) && o != null ? o.ToString() : "";
        }

        static readonly string[] Events = { "MESSAGE_CREATE", "VOICE_STATE_CREATE", "VOICE_STATE_DELETE" };

        // An error is no matter: then it was not listened to.
        static void Unsubscribe(string channel)
        {
            foreach (string evt in Events) Ask("UNSUBSCRIBE", new Json { { "channel_id", channel } }, evt);
        }

        static void Subscribe(string channel)
        {
            Talk t;
            var args = new Json { { "channel_id", channel } };
            foreach (string evt in Events)
            {
                Json r = Ask("SUBSCRIBE", args, evt);
                if (Str(r, "evt") != "ERROR") continue;
                lock (gate) if (talks.TryGetValue(channel, out t)) t.Problem = "Discord does not know the direct message " + channel;
                return;
            }
            // Who is calling already, and the name if only a link was given.
            Json data = Under(Ask("GET_CHANNEL", args), "data");
            object list;
            lock (gate)
            {
                if (!talks.TryGetValue(channel, out t)) return;   // removed in the meantime
                t.Problem = null;
                if (data != null && data.TryGetValue("voice_states", out list) && list is IEnumerable)
                    foreach (Json v in ((IEnumerable)list).OfType<Json>()) Voice(t, Under(v, "user"), true);
            }
        }

        static void Handle(Json m)
        {
            string evt = Str(m, "evt");
            Json data = Under(m, "data");
            if (data == null) return;
            if (evt == "MESSAGE_CREATE") Message(Str(data, "channel_id"), Under(data, "message"));
            else if (evt == "VOICE_STATE_CREATE" || evt == "VOICE_STATE_DELETE") VoiceChanged();
        }

        static void Message(string channel, Json message)
        {
            Json author = Under(message, "author");
            lock (gate)
            {
                Talk t;
                if (author == null || !talks.TryGetValue(channel, out t)) return;
                if (Str(author, "id") == self) { t.Unread = 0; return; }   // answered
                string nick = Str(message, "nick"), global = Str(author, "global_name");
                t.Name = nick.Length > 0 ? nick : global.Length > 0 ? global : Str(author, "username");
                bool call = Str(message, "type") == "3";
                t.Text = call ? "Call" : Str(message, "content").Length > 0 ? Str(message, "content") : "Sent a file or a picture";
                t.Unread++;
                t.Last = DateTime.UtcNow;
            }
        }

        // A voice event does not say which channel it was in, so each is asked who is in its call.
        static bool voicesStale;
        static void VoiceChanged() { voicesStale = true; }

        static void Voices()
        {
            List<string> channels;
            lock (gate) channels = talks.Where(t => t.Value.Listening && t.Value.Problem == null).Select(t => t.Key).ToList();
            foreach (string channel in channels)
            {
                Json data = Under(Ask("GET_CHANNEL", new Json { { "channel_id", channel } }), "data");
                object list;
                if (data == null || !data.TryGetValue("voice_states", out list) || !(list is IEnumerable)) list = new object[0];
                lock (gate)
                {
                    Talk t;
                    if (!talks.TryGetValue(channel, out t)) continue;   // removed in the meantime
                    var now = ((IEnumerable)list).OfType<Json>().Select(v => Str(Under(v, "user"), "id")).ToList();
                    t.Voices.Clear();
                    foreach (string who in now) t.Voices.Add(who);
                    if (now.Count == 0) t.Answered = false;
                    else if (now.Contains(self)) { t.Answered = true; t.Unread = 0; }
                    if (now.Any(who => who != self)) t.Last = DateTime.UtcNow;
                }
            }
        }

        static void Voice(Talk t, Json user, bool there)
        {
            string id = Str(user, "id");
            if (id.Length == 0) return;
            if (there) t.Voices.Add(id); else t.Voices.Remove(id);
            if (id == self && there) { t.Answered = true; t.Unread = 0; }
            if (id != self && there) t.Last = DateTime.UtcNow;
        }

        // ---- Signing in ---------------------------------------------------------------------

        static string TokenFile
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeatWindows", "discord.token"); }
        }

        static void SignInTo(string id)
        {
            string refresh = null;
            try
            {
                string[] saved = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenFile), null, DataProtectionScope.CurrentUser)).Split('\n');
                if (saved.Length == 2 && saved[0] == id) refresh = saved[1];
            }
            catch (IOException) { }
            catch (CryptographicException) { }

            Json token = null;
            if (refresh != null)
                try { token = Token(new NameValueCollection { { "client_id", id }, { "grant_type", "refresh_token" }, { "refresh_token", refresh } }); }
                catch (WebException ex)
                {
                    var answer = ex.Response as HttpWebResponse;
                    if (answer == null || answer.StatusCode != HttpStatusCode.BadRequest) throw;   // offline: try later
                    File.Delete(TokenFile);                                                        // no longer good
                }
            if (token == null) token = Authorize(id);

            Directory.CreateDirectory(Path.GetDirectoryName(TokenFile));
            File.WriteAllBytes(TokenFile, ProtectedData.Protect(Encoding.UTF8.GetBytes(id + "\n" + Str(token, "refresh_token")), null, DataProtectionScope.CurrentUser));

            Json r = Ask("AUTHENTICATE", new Json { { "access_token", Str(token, "access_token") } });
            if (Str(r, "evt") == "ERROR") throw new IOException(Str(Under(r, "data"), "message"));
            lock (gate) self = Str(Under(Under(r, "data"), "user"), "id");
        }

        // Asks the user in Discord, but only after a click, so a refusal is not asked again and again.
        static Json Authorize(string id)
        {
            Set(DiscordState.NeedsSignIn);
            while (true)
            {
                lock (gate)
                    if (signIn) { signIn = false; break; }
                    else if (app != id) throw new IOException("The application ID was changed.");
                if (Next(500, false) == null) continue;
            }
            Set(DiscordState.SigningIn);
            var random = new byte[32];
            using (var r = RandomNumberGenerator.Create()) r.GetBytes(random);
            string verifier = Base64(random), challenge;
            using (var sha = SHA256.Create()) challenge = Base64(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            Json a = Ask("AUTHORIZE", new Json { { "client_id", id }, { "scopes", new[] { "rpc", "messages.read", "rpc.voice.read" } },
                { "code_challenge", challenge }, { "code_challenge_method", "S256" } }, null, 120000);
            if (Str(a, "evt") == "ERROR") throw new IOException(Str(Under(a, "data"), "message"));
            return Token(new NameValueCollection { { "client_id", id }, { "grant_type", "authorization_code" },
                { "code", Str(Under(a, "data"), "code") }, { "code_verifier", verifier }, { "redirect_uri", "http://localhost" } });
        }

        static string Base64(byte[] bytes) { return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

        static Json Token(NameValueCollection form)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var web = new WebClient())
                return new JavaScriptSerializer().Deserialize<Json>(Encoding.UTF8.GetString(web.UploadValues("https://discord.com/api/oauth2/token", form)));
        }
    }
}
