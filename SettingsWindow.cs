// The settings window. Changes take effect at once.
using System;
using System.Windows;

namespace NeatWindows
{
    class SettingsWindow : Window
    {
        readonly Controller owner;

        public SettingsWindow(Controller owner)
        {
            this.owner = owner;
            Title = "NeatWindows settings";
        }

        // Shows the page of one folder, or the general page for null.
        public void ShowFolder(Folder folder) { }

        // Reads everything again: the settings file was edited, or a folder was changed elsewhere.
        public void Reload() { }
    }
}
