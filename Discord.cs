// What Discord has told Windows: its notifications, read with Windows' notification listener. Nothing
// is asked of Discord itself, so no login or token is used. What Discord does not notify, such as a
// muted chat, is not seen here.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NeatWindows
{
    class DiscordNote
    {
        public string Title = "", Text = "";
        public DateTime Time;                    // universal
    }

    class DiscordData
    {
        public bool Allowed;                     // may notifications be read at all
        public bool Off;                         // Windows drops Discord's notifications
        public List<DiscordNote> Notes = new List<DiscordNote>();
    }

    // What is waiting from one of the chosen people.
    class DiscordPerson
    {
        public string Name, Text = "", Where = "";
        public int Unread;
        public bool Calling;
        public DateTime Last;
    }

    // Get is called, and answered, on the window thread; the work is done away from it.
    static class Discord
    {
        static List<Action<DiscordData>> waiting;

        // A call rings for a short while; its notification stays long after.
        static readonly TimeSpan Ringing = TimeSpan.FromSeconds(45);
        static readonly Regex Call = new Regex(@"^(incoming call\b.*|.{0,40}\b(is calling|started a call)\b.{0,20})$", RegexOptions.IgnoreCase);

        public static void Get(Action<DiscordData> done)
        {
            if (waiting != null)
            {
                waiting.Add(done);
                return;
            }
            var list = waiting = new List<Action<DiscordData>> { done };
            var ui = Application.Current.Dispatcher;
            ThreadPool.QueueUserWorkItem(delegate
            {
                DiscordData data = null;         // stays null if reading failed just now
                try { data = Read(); }
                catch (Exception) { }
                ui.BeginInvoke(new Action(() =>
                {
                    waiting = null;
                    foreach (Action<DiscordData> a in list) a(data);
                }));
            });
        }

        static T Wait<T>(IAsyncOperation<T> call)
        {
            for (int i = 0; call.Status == AsyncStatus.Started; i++)
            {
                if (i == 500) { call.Cancel(); throw new TimeoutException(); }
                Thread.Sleep(10);
            }
            return call.GetResults();
        }

        static DiscordData Read()
        {
            var data = new DiscordData();
            var listener = UserNotificationListener.Current;
            var status = listener.GetAccessStatus();
            if (status == UserNotificationListenerAccessStatus.Unspecified) status = Wait(listener.RequestAccessAsync());
            data.Allowed = status == UserNotificationListenerAccessStatus.Allowed;
            if (!data.Allowed) return data;
            try { data.Off = ToastNotificationManager.CreateToastNotifier("com.squirrel.Discord.Discord").Setting != NotificationSetting.Enabled; }
            catch (Exception) { }   // Discord is not installed that way: not known
            foreach (UserNotification n in Wait(listener.GetNotificationsAsync(NotificationKinds.Toast)))
                try
                {
                    // Discord, DiscordPTB and DiscordCanary.
                    if (n.AppInfo.AppUserModelId.IndexOf("discord", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var binding = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                    if (binding == null) continue;
                    var texts = binding.GetTextElements().Select(t => t.Text ?? "").ToList();
                    if (texts.Count == 0) continue;
                    data.Notes.Add(new DiscordNote { Title = texts[0], Text = string.Join(" ", texts.Skip(1).ToArray()), Time = n.CreationTime.UtcDateTime });
                }
                catch (Exception) { }   // one that cannot be read does not hide the others
            return data;
        }

        public static string[] Names(string list)
        {
            return (list ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        // Only the named people, callers first and then the newest. A title is the name alone, or the
        // name and where it was written in brackets. read gives the time up to which one was seen.
        public static List<DiscordPerson> Sort(IEnumerable<DiscordNote> notes, string[] names, Func<string, DateTime> read, DateTime now)
        {
            var people = new List<DiscordPerson>();
            foreach (string name in names)
            {
                var person = new DiscordPerson { Name = name };
                DateTime seen = read(name);
                foreach (DiscordNote n in notes.OrderBy(n => n.Time))
                {
                    string title = n.Title.Trim();
                    bool direct = title.Equals(name, StringComparison.OrdinalIgnoreCase);
                    if (!direct && !title.StartsWith(name + " (", StringComparison.OrdinalIgnoreCase)) continue;
                    if (n.Time <= seen) continue;
                    if (Call.IsMatch(n.Text.Trim()))
                    {
                        if (now - n.Time > Ringing) continue;
                        person.Calling = true;
                    }
                    else
                    {
                        person.Unread++;
                        person.Text = n.Text;
                        person.Where = direct ? "" : title.Substring(name.Length).Trim(' ', '(', ')');
                    }
                    person.Last = n.Time;
                }
                if (person.Unread > 0 || person.Calling) people.Add(person);
            }
            return people.OrderByDescending(p => p.Calling).ThenByDescending(p => p.Last).ToList();
        }
    }
}
