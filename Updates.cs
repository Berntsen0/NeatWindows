// Looks on GitHub for a newer version of NeatWindows, and installs it when the user asks for that.
// What is downloaded only runs if it is signed with the key that release.ps1 uses, whoever put it there.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Threading;

namespace NeatWindows
{
    class Updater
    {
        public const string Page = "https://github.com/Berntsen0/NeatWindows/releases/latest";
        const string Newest = "https://api.github.com/repos/Berntsen0/NeatWindows/releases/latest";

        // The public half of the signing key. The other half is only on the developer's PC.
        const string Key = "<RSAKeyValue><Modulus>zj7rtOcvFznAgZFKNr7Y6kVV1iEOErx36vNAv7lFi1IZc47gVw0g44PoMaiX69uwFm5iUVelzSbgnP8jtpgjhWJ3wOPPOjaDGAlJd/8fNWjndv1vOZQ7wXKBlvTvgETuhYVCZnrpuefSRw/EJrbnKPYWMrrNoGb5m1Kh5bbLwreQxNJzzQy7Iqn48ZZuN2zpDXPnpUzG6s1q9DWuKkqbg8HMYnXxMC72lyAdlVI3YnC4zc0QV/W6f8UIWcmVgSTgbNCJ0au+t9L0DngIHzSy5gzPPS6ilzsnwvbIiTB7MN0AfieHOG9jrLGuGzm2rbnufFO15nz6R3cXgVU1ssNlk6SzLFTw7NdxW+mUnXsaXo+jL3Af1qW7+85Y+qNQ3TE/R+xwQleUPcbXlg+BFgUMQ2XY0vznR6KTINo68NV7i5dIDB9y7uca0BGDQamgB/1mqKsFX8/oFck6uHDUh9KjJwa2gw8unHA+gDT1KbLWMUabq4jMcIRjAYQwE1gNNbcB</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";

        class Release { public Version Version; public string Setup, Signature; }

        readonly Func<bool> wanted;
        readonly Action<string> tell;
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly string from;
        DateTime last;
        Release found;
        Version told;

        // Something for the About page changed.
        public event Action Changed;

        public bool Busy { get; private set; }

        // The newer version, or null.
        public string Found { get { return found == null ? null : found.Version.ToString(3); } }

        // What to say about it, or null if there is nothing to say yet.
        public string Status { get; private set; }

        // wanted: may it look by itself. tell: shows a message by the clock.
        public Updater(Func<bool> wanted, Action<string> tell)
        {
            this.wanted = wanted;
            this.tell = tell;
            // Lets a test use a pretend release. The signature is checked all the same.
            string test = Environment.GetEnvironmentVariable("NEATWINDOWS_TEST_UPDATES");
            from = string.IsNullOrEmpty(test) ? Newest : test;
            timer.Interval = TimeSpan.FromSeconds(from == Newest ? 60 : 2);   // not in the rush of signing in
            timer.Tick += delegate
            {
                timer.Interval = TimeSpan.FromMinutes(30);
                if (this.wanted() && DateTime.UtcNow - last > TimeSpan.FromHours(24)) Look(false);
            };
            timer.Start();
            ThreadPool.QueueUserWorkItem(delegate { RemoveOld(); });
        }

        public void Stop() { timer.Stop(); }

        public static Version Running
        {
            get
            {
                Version v = Assembly.GetExecutingAssembly().GetName().Version;
                return new Version(v.Major, v.Minor, v.Build);
            }
        }

        // asked: the user pressed the button, so say what went wrong too.
        public void Look(bool asked)
        {
            if (Busy) return;
            last = DateTime.UtcNow;
            if (asked) Say("Looking...");
            Do(() =>
            {
                Release newest = Read();
                return () =>
                {
                    found = newest != null && newest.Version > Running ? newest : null;
                    Say(found != null ? "Version " + Found + " is available."
                        : newest == null ? "There is no version to download yet." : "You have the newest version.");
                    if (found == null || asked || found.Version.Equals(told)) return;
                    told = found.Version;   // once, until the next start
                    tell("NeatWindows " + Found + " is available. Click here to update.");
                };
            }, ex => { if (asked) Say("GitHub could not be asked: " + ex.Message); });
        }

        // Downloads the newer version, checks it and runs its installer. That closes this copy and starts the new one.
        public void Install()
        {
            if (Busy || found == null) return;
            if (!Installer.IsInstalled)   // nothing to update in place: the user put this copy here
            {
                Process.Start(Page);
                return;
            }
            Release r = found;
            Say("Downloading version " + Found + "...");
            Do(() =>
            {
                string folder = Path.Combine(Path.GetTempPath(), Prefix + Guid.NewGuid().ToString("N"));
                try
                {
                    byte[] signature;
                    string setup = Path.Combine(folder, "NeatWindows-Setup.exe");
                    Directory.CreateDirectory(folder);
                    using (WebClient web = Web())
                    {
                        signature = Convert.FromBase64String(web.DownloadString(r.Signature).Trim());
                        web.DownloadFile(r.Setup, setup);
                    }
                    // Nobody can change the file between the check and the start while it is held.
                    using (var held = new FileStream(setup, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (!Signed(held, signature)) throw new InvalidDataException("the file is not signed by the maker of NeatWindows.");
                        if (AssemblyName.GetAssemblyName(setup).Version != new Version(r.Version.Major, r.Version.Minor, r.Version.Build, 0))
                            throw new InvalidDataException("the file is of another version than it should be.");
                        using (Process p = Process.Start(new ProcessStartInfo(setup, "--update") { UseShellExecute = false }))
                            p.WaitForExit();
                    }
                    // Still here: the installer did not get to close this copy, and has said why.
                    return () => Say("Version " + r.Version + " was not installed.");
                }
                finally { Remove(folder); }
            }, ex => Say("Not updated: " + Reason(ex)));
        }

        // Smart App Control, or a rule of a company, blocks programs that are not signed by a company Windows knows.
        static string Reason(Exception ex)
        {
            var refused = ex as System.ComponentModel.Win32Exception;
            return refused != null && refused.NativeErrorCode == 4551   // ERROR_SYSTEM_INTEGRITY_POLICY_VIOLATION
                ? "Windows blocked the new version, because it is not signed by a company Windows knows. This is usually Smart App Control. The version you have keeps working."
                : ex.Message;
        }

        // ---- The work

        // Runs work beside the window, and then what it returns, or failed, in it.
        void Do(Func<Action> work, Action<Exception> failed)
        {
            Busy = true;
            Tell();
            Dispatcher ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Action next;
                try { next = work(); }
                catch (Exception ex) { next = () => failed(ex); }
                ui.BeginInvoke(new Action(() => { Busy = false; next(); Tell(); }));
            });
        }

        void Say(string what) { Status = what; Tell(); }

        void Tell() { if (Changed != null) Changed(); }

        static WebClient Web()
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;   // TLS 1.2
            var web = new WebClient { Encoding = Encoding.UTF8 };
            web.Headers[HttpRequestHeader.UserAgent] = "NeatWindows";   // GitHub refuses without one
            return web;
        }

        // The newest release, or null if there is none for this Windows.
        Release Read()
        {
            Dictionary<string, object> all;
            try { using (WebClient web = Web()) all = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(web.DownloadString(from)); }
            catch (WebException ex)
            {
                var answer = ex.Response as HttpWebResponse;
                if (answer != null && answer.StatusCode == HttpStatusCode.NotFound) return null;
                throw;
            }
            Version v;
            if (!Version.TryParse(((string)all["tag_name"]).TrimStart('v'), out v) || v.Build < 0) return null;
            var links = ((object[])all["assets"]).Cast<Dictionary<string, object>>()
                .ToDictionary(a => (string)a["name"], a => (string)a["browser_download_url"]);
            // For the Windows that runs now, not the one this was built for: the PC may have gone from 10 to 11 since.
            string name = "NeatWindows-Setup-Windows" + WindowsVersion.Running + ".exe", setup, signature;
            if (!links.TryGetValue(name, out setup) || !links.TryGetValue(name + ".sig", out signature)) return null;
            return new Release { Version = new Version(v.Major, v.Minor, v.Build), Setup = setup, Signature = signature };
        }

        static bool Signed(Stream file, byte[] signature)
        {
            using (var rsa = new RSACryptoServiceProvider { PersistKeyInCsp = false })
            using (var sha = SHA256.Create())
            {
                rsa.FromXmlString(Key);
                return rsa.VerifyHash(sha.ComputeHash(file), "SHA256", signature);
            }
        }

        const string Prefix = "NeatWindows-update-";

        static void Remove(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // The installer of the last update could not be removed while it ran.
        static void RemoveOld()
        {
            try
            {
                foreach (string f in Directory.GetDirectories(Path.GetTempPath(), Prefix + "*"))
                    if (DateTime.UtcNow - Directory.GetCreationTimeUtc(f) > TimeSpan.FromMinutes(10)) Remove(f);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
