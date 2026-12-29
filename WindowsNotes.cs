// The notifications of other programs, read from Windows' own list of them, and the switch that keeps
// Windows from showing their banners. The banners are turned off per program in the registry, which
// leaves the notifications in the list; what was there before is remembered, to put back.
// Their sounds are turned off with one value for all programs, remembered the same way.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.Win32;
using Windows.Foundation;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace NeatWindows
{
    class WindowsNote
    {
        public uint Id;
        public string App = "", AppName = "", Title = "", Text = "";
    }

    static class WindowsNotes
    {
        const string Settings = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";
        const string Banner = "ShowBanner";
        const string Sound = "NOC_GLOBAL_SETTING_ALLOW_NOTIFICATION_SOUND";   // "Allow notifications to play sounds"

        static T Wait<T>(IAsyncOperation<T> call)
        {
            for (int i = 0; call.Status == AsyncStatus.Started; i++)
            {
                if (i == 500) { call.Cancel(); throw new TimeoutException(); }
                Thread.Sleep(10);
            }
            return call.GetResults();
        }

        // All that are in the list now; null if they may not be read. Call away from the window thread.
        public static List<WindowsNote> Read()
        {
            var listener = UserNotificationListener.Current;
            var status = listener.GetAccessStatus();
            if (status == UserNotificationListenerAccessStatus.Unspecified) status = Wait(listener.RequestAccessAsync());
            if (status != UserNotificationListenerAccessStatus.Allowed) return null;
            var notes = new List<WindowsNote>();
            foreach (UserNotification n in Wait(listener.GetNotificationsAsync(NotificationKinds.Toast)))
            {
                var note = new WindowsNote { Id = n.Id };
                try
                {
                    note.App = n.AppInfo.AppUserModelId ?? "";
                    note.AppName = n.AppInfo.DisplayInfo.DisplayName ?? "";
                }
                catch (Exception) { }   // some senders have no description
                try
                {
                    var binding = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric);
                    var texts = binding.GetTextElements().Select(t => t.Text ?? "").ToList();
                    if (texts.Count > 0) note.Title = texts[0];
                    note.Text = string.Join(" ", texts.Skip(1).ToArray());
                }
                catch (Exception) { }
                notes.Add(note);
            }
            return notes;
        }

        // The IDs of the programs Windows knows of: each has a key with its settings. An ID can be a path, such as
        // {a folder}\Program\Program.exe, and then its key lies deeper. The keys on the way there belong to no program.
        static IEnumerable<string> Known(RegistryKey under, string way = "")
        {
            foreach (string name in under.GetSubKeyNames())
                using (RegistryKey key = under.OpenSubKey(name))
                {
                    if (key == null) continue;
                    if (key.SubKeyCount == 0 || key.GetValueNames().Any(v => v != Banner)) yield return way + name;
                    foreach (string id in Known(key, way + name + "\\")) yield return id;
                }
        }

        // Turns the banners off for every program Windows knows of, and these. before gets what each
        // had, -1 for nothing. True if something new went into it, so that it has to be saved.
        public static bool Hide(IDictionary<string, int> before, IEnumerable<string> more, Action save)
        {
            using (RegistryKey all = Registry.CurrentUser.CreateSubKey(Settings))
            {
                var apps = Known(all).Concat(more.Where(a => a.Length > 0))
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                var fresh = apps.Where(a => !before.ContainsKey(a)).ToList();
                foreach (string app in fresh)
                    using (RegistryKey key = all.OpenSubKey(app))
                    {
                        object value = key == null ? null : key.GetValue(Banner);
                        before[app] = value is int ? (int)value : -1;
                    }
                if (fresh.Count > 0) save();   // before changing them, so that the old values are never lost
                foreach (string app in apps)
                    using (RegistryKey key = all.CreateSubKey(app))
                        if (!0.Equals(key.GetValue(Banner))) key.SetValue(Banner, 0, RegistryValueKind.DWord);
                return fresh.Count > 0;
            }
        }

        public static void Mute(NotificationOptions o, Action save)
        {
            using (RegistryKey all = Registry.CurrentUser.CreateSubKey(Settings))
            {
                object value = all.GetValue(Sound);
                if (o.soundBefore == null)
                {
                    o.soundBefore = value is int ? (int)value : -1;
                    save();   // before changing it, as for the banners
                }
                if (!0.Equals(value)) all.SetValue(Sound, 0, RegistryValueKind.DWord);
            }
        }

        public static void Unmute(NotificationOptions o)
        {
            if (o.soundBefore == null) return;
            using (RegistryKey all = Registry.CurrentUser.OpenSubKey(Settings, true))
                if (all != null)
                {
                    if (o.soundBefore < 0) all.DeleteValue(Sound, false);
                    else all.SetValue(Sound, o.soundBefore.Value, RegistryValueKind.DWord);
                }
            o.soundBefore = null;
        }

        public static void Restore(IDictionary<string, int> before)
        {
            using (RegistryKey all = Registry.CurrentUser.OpenSubKey(Settings, true))
            {
                if (all == null) return;
                foreach (var app in before)
                    using (RegistryKey key = all.OpenSubKey(app.Key, true))
                    {
                        if (key == null) continue;
                        if (app.Value < 0) key.DeleteValue(Banner, false);
                        else key.SetValue(Banner, app.Value, RegistryValueKind.DWord);
                    }
            }
        }
    }
}
