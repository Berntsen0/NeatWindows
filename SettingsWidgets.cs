// The Widgets page of the settings window: the presets to add from, and the widgets there are.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace NeatWindows
{
    partial class SettingsWindow
    {
        string widgetId;                 // the selected widget
        int widgetTab = -1;              // 0: your widgets, 1: add; -1: not chosen yet
        string addedNote;                // said after adding from a preset
        string addedName;                // the preset just added, to say so on its card
        ListBox widgetList;
        string search = "";              // in Add widgets
        readonly HashSet<string> openGroups = new HashSet<string>();   // the categories dropped down
        readonly List<Action> commits = new List<Action>();   // text fields that save when left

        // Shows the widgets page, at one widget unless it is null.
        public void ShowWidget(Widget widget)
        {
            CommitName();
            addedNote = addedName = null;
            widgetId = widget == null ? widgetId : widget.id;
            widgetTab = widget == null ? 1 : 0;
            page = WidgetsPage;
            nav.SelectedIndex = WidgetsPage;
            Build();
            scroll.ScrollToTop();
        }

        Widget SelectedWidget() { return owner.Config.widgets.FirstOrDefault(w => w.id == widgetId); }

        // What the page shows of the widgets, to notice changes made on the desktop. Not what is
        // written in them, so that typing in a note does not redraw this page.
        string WidgetSignature()
        {
            return string.Join("\n", owner.Config.widgets.Select(w => string.Join("|", new object[]
                { w.id, w.kind, w.show, w.scale, w.back, w.opacity, w.color, w.ink, w.locked, w.width, w.height })).ToArray());
        }

        // Its own name if it has one, or else its kind and what tells it apart.
        static string WidgetName(Widget w)
        {
            if (!string.IsNullOrWhiteSpace(w.name)) return w.name.Trim();
            WidgetKind kind = WidgetCatalog.Of(w.kind);
            if (kind == null) return "Unknown widget (" + w.kind + ")";
            string detail = w.Get("title").Trim();
            if (w.kind == "weather") detail = w.Get("city").Trim();
            if (w.kind == "clock") detail = w.Get("face") == "analog" ? "analog" : "digital";
            if (w.kind == "timer" && detail.Length == 0) detail = w.Get("mode") == "stopwatch" ? "stopwatch" : w.Get("mode") == "work" ? "work" : w.Get("minutes", "25") + " min";
            if (w.kind == "note") detail = w.Get("text").Trim().Split('\n')[0].Trim();
            if (w.kind == "textfile") detail = WidgetView.LastPart(w.Get("path"));
            if (w.kind == "script") detail = detail.Length > 0 ? detail : WidgetView.LastPart(w.Get("script"));
            if (w.kind == "photos") detail = WidgetView.LastPart(w.Get("folder"));
            if (detail.Length > 30) detail = detail.Substring(0, 30) + "...";
            return detail.Length == 0 || detail == kind.Name ? kind.Name : kind.Name + ": " + detail;
        }

        // The names in the list, with numbers where two would read the same.
        List<string> ListNames()
        {
            var seen = new Dictionary<string, int>();
            var names = new List<string>();
            foreach (Widget w in owner.Config.widgets)
            {
                string name = WidgetName(w);
                int n;
                seen.TryGetValue(name, out n);
                seen[name] = ++n;
                names.Add(n == 1 ? name : name + " (" + n + ")");
            }
            return names;
        }

        // Writes the rows of the list again, after a name or the way of showing changed.
        void RefreshWidgetLines()
        {
            List<string> names = ListNames();
            if (widgetList == null || widgetList.Items.Count != names.Count) return;
            for (int i = 0; i < names.Count; i++)
            {
                var item = (ListBoxItem)widgetList.Items[i];
                var line = new DockPanel();
                TextBlock when = Faint(owner.Config.widgets[i].show == "always" ? "Always shown" : "With the folders");
                DockPanel.SetDock(when, Dock.Right);
                line.Children.Add(when);
                line.Children.Add(new TextBlock { Text = names[i], TextTrimming = TextTrimming.CharacterEllipsis });
                item.Content = line;
                AutomationProperties.SetName(item, names[i]);
            }
        }

        void WidgetsList(StackPanel body)
        {
            shown = WidgetSignature();
            int count = owner.Config.widgets.Count;
            if (widgetTab < 0) widgetTab = count == 0 ? 1 : 0;
            ListBox tabs = Choice("Widgets tab", new[] { "Your widgets (" + count + ")", "Add widgets" }, widgetTab, i =>
            {
                if (i == widgetTab) return;
                widgetTab = i;
                addedNote = addedName = null;
                Dispatcher.BeginInvoke(new Action(() => { CommitName(); Build(); scroll.ScrollToTop(); }));
            });
            tabs.HorizontalAlignment = HorizontalAlignment.Left;
            tabs.Margin = new Thickness(0, 16, 0, 0);
            body.Children.Add(tabs);
            if (widgetTab == 1) AddWidgets(body);
            else YourWidgets(body);
        }

        // ---- Adding

        void AddWidgets(StackPanel body)
        {
            TextBlock note = Faint(addedNote ?? "Click one to put it on your desktop. It can be changed afterwards.");
            note.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(note);

            // The search shows and hides what is already there, so the box keeps the cursor.
            TextBox box = Field("Search widgets", search, double.NaN);
            var prompt = Faint("Search widgets, such as clock, note or music");
            prompt.IsHitTestVisible = false;
            prompt.Margin = new Thickness(10, 0, 10, 0);
            prompt.VerticalAlignment = VerticalAlignment.Center;
            var find = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            find.Children.Add(box);
            find.Children.Add(prompt);
            body.Children.Add(find);
            TextBlock nothing = Faint("No widgets match. Try another word.");
            nothing.Margin = new Thickness(0, 14, 0, 0);
            body.Children.Add(nothing);

            var filters = new List<Func<string[], int>>();   // each returns how many it shows
            if (owner.Config.presets.Count > 0) filters.Add(OwnPresets(body));
            filters.Add(PresetGroups(body));
            filters.Add(PresetSets(body));

            Action apply = () =>
            {
                string[] words = search.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                int found = 0;
                foreach (var filter in filters) found += filter(words);
                prompt.Visibility = search.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                nothing.Visibility = found == 0 ? Visibility.Visible : Visibility.Collapsed;
            };
            box.TextChanged += delegate { search = box.Text; apply(); };
            box.KeyDown += (o, e) => { if (e.Key == Key.Escape && box.Text.Length > 0) { box.Text = ""; e.Handled = true; } };
            apply();
        }

        // What a search looks in for a kind of widget.
        static string Words(WidgetKind kind) { return kind.Id + " " + kind.Name + " " + kind.Category + " " + kind.Keywords; }

        static bool Matches(string[] words, string text)
        {
            return words.All(w => text.IndexOf(w, StringComparison.CurrentCultureIgnoreCase) >= 0);
        }

        // Hides the rows of a card that do not match, without a line above the first one left.
        static int FilterRows(StackPanel card, List<string> texts, string[] words)
        {
            int left = 0;
            for (int i = 0; i < texts.Count; i++)
            {
                var line = (Border)card.Children[i];
                bool match = Matches(words, texts[i]);
                line.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) line.BorderThickness = new Thickness(0, left++ == 0 ? 0 : 1, 0, 0);
            }
            return left;
        }

        // A button that opens and closes what is under it: an arrow, a name and a number.
        Button Fold(string name, string text, string note, out Action<bool> setOpen)
        {
            var arrow = new TextBlock
            {
                FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 10, Width = 22, VerticalAlignment = VerticalAlignment.Center
            };
            var line = new DockPanel();
            DockPanel.SetDock(arrow, Dock.Left);
            line.Children.Add(arrow);
            TextBlock after = Faint(note);
            DockPanel.SetDock(after, Dock.Right);
            line.Children.Add(after);
            line.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold });
            var button = new Button { Content = line, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 8, 12, 8) };
            button.Template = (ControlTemplate)XamlReader.Parse(FoldTemplate);
            AutomationProperties.SetName(button, name);
            setOpen = open => arrow.Text = open ? "\uE70D" : "\uE76C";
            return button;
        }

        // As the other buttons, but with what is in it across the whole width.
        const string FoldTemplate = @"
<ControlTemplate TargetType='Button' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Grid>
    <Border CornerRadius='5' Background='{TemplateBinding Background}' BorderBrush='{DynamicResource Line}' BorderThickness='1'/>
    <Border x:Name='over' CornerRadius='5' Background='{DynamicResource Hover}' Opacity='0'/>
    <ContentPresenter Margin='{TemplateBinding Padding}' VerticalAlignment='Center'/>
  </Grid>
  <ControlTemplate.Triggers>
    <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='over' Property='Opacity' Value='1'/></Trigger>
  </ControlTemplate.Triggers>
</ControlTemplate>";

        // The presets, in a group that drops down for each category.
        Func<string[], int> PresetGroups(StackPanel body)
        {
            var whole = new StackPanel();
            body.Children.Add(whole);
            whole.Children.Add(new TextBlock { Text = "Presets", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 8) });
            var groups = new List<Func<string[], int>>();
            foreach (string each in WidgetCatalog.Categories)
            {
                string category = each;
                List<Preset> presets = WidgetCatalog.Presets.Where(p => WidgetCatalog.Of(p.Kind).Category == category).ToList();
                if (presets.Count == 0) continue;
                Action<bool> arrow;
                Button header = Fold("Category " + category, category, presets.Count.ToString(), out arrow);
                var number = (TextBlock)((DockPanel)header.Content).Children[1];
                var grid = new WrapPanel { Margin = new Thickness(-4, 4, -4, 4) };
                var group = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
                group.Children.Add(header);
                group.Children.Add(grid);
                whole.Children.Add(group);

                Func<string[], int> filter = words =>
                {
                    List<bool> match = presets.Select(p => Matches(words,
                        p.Name + " " + p.Explain + " " + Words(WidgetCatalog.Of(p.Kind)))).ToList();
                    int count = match.Count(m => m);
                    // A search opens the groups with something to show.
                    bool open = words.Length > 0 ? count > 0 : openGroups.Contains(category);
                    // The pictures are live, so they are made only when first looked at.
                    if (open && grid.Children.Count == 0)
                        foreach (Preset preset in presets) grid.Children.Add(PresetCard(preset));
                    for (int i = 0; i < grid.Children.Count; i++)
                        grid.Children[i].Visibility = match[i] ? Visibility.Visible : Visibility.Collapsed;
                    grid.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    group.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
                    arrow(open);
                    number.Text = count.ToString();
                    return count;
                };
                header.Click += delegate
                {
                    if (search.Trim().Length > 0) return;
                    if (!openGroups.Remove(category)) openGroups.Add(category);
                    filter(new string[0]);
                };
                groups.Add(filter);
            }
            return words =>
            {
                int count = groups.Sum(g => g(words));
                whole.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
                return count;
            };
        }

        Func<string[], int> PresetSets(StackPanel body)
        {
            var whole = new StackPanel();
            body.Children.Add(whole);
            StackPanel card = Section(whole, "Sets");
            var texts = new List<string>();
            foreach (PresetSet set in WidgetCatalog.Sets)
            {
                PresetSet chosen = set;
                Row(card, chosen.Name, chosen.Explain, Button("Add set: " + chosen.Name, "Add", () =>
                {
                    foreach (string name in chosen.Presets) owner.Widgets.Add(WidgetCatalog.Named(name));
                    Added("Added the set " + chosen.Name + ".");
                }));
                texts.Add(chosen.Name + " " + chosen.Explain + " " + string.Join(" ", chosen.Presets));
            }
            return words =>
            {
                int count = FilterRows(card, texts, words);
                whole.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
                return count;
            };
        }

        // Presets the user saved from their own widgets.
        Func<string[], int> OwnPresets(StackPanel body)
        {
            var whole = new StackPanel();
            body.Children.Add(whole);
            StackPanel card = Section(whole, "Your presets");
            var texts = new List<string>();
            foreach (Widget p in owner.Config.presets.Where(p => WidgetCatalog.Of(p.kind) != null).ToList())
            {
                Widget saved = p;
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                buttons.Children.Add(Button("Add preset: " + saved.name, "Add", () =>
                {
                    owner.Widgets.Add(saved);
                    Added("Added " + saved.name + " to your desktop.");
                }));
                Button delete = Button("Delete preset: " + saved.name, "Delete", () =>
                {
                    owner.Config.presets.Remove(saved);
                    owner.Save();
                    Added("Deleted the preset " + saved.name + ".");
                });
                delete.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(delete);
                WidgetKind kind = WidgetCatalog.Of(saved.kind);
                Row(card, saved.name, kind.Name, buttons);
                texts.Add(saved.name + " " + Words(kind));
            }
            return words =>
            {
                int count = FilterRows(card, texts, words);
                whole.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
                return count;
            };
        }

        // ---- Connecting Discord

        DiscordSetup guide;
        DiscordPeople people;   // the list on the page now, or null

        // The row that opens the guide with pictures, on the pages that ask for an application ID.
        void DiscordGuide(StackPanel card, Func<string> app, Action<string> setApp, Func<string> people, Action<string> setPeople)
        {
            Button start = Button("Set up Discord", "Start guide", () =>
            {
                if (guide != null) { guide.Activate(); return; }
                CommitName();
                Action<string> everywhere = id =>
                {
                    setApp(id);
                    foreach (Widget w in owner.Config.widgets.Where(w => w.kind == "discord" && w.Get("app") != id).ToList())
                    {
                        w.Set("app", id);
                        owner.Widgets.Changed(w);
                    }
                    if (owner.Config.notifications.app.Length > 0) owner.Config.notifications.app = id;
                    owner.SaveSoon();
                };
                guide = new DiscordSetup(owner, root.Resources, app, everywhere, people, v => { setPeople(v); RefreshPeople(); }) { Owner = this };
                // The fields on the page are made again, to show what the guide saved.
                guide.Closed += delegate { guide = null; commits.Clear(); Build(); };
                guide.Show();
            });
            start.Style = Res("Primary");
            Row(card, "New to this? Set up step by step", "With a picture of every click. About five minutes.", start);
        }

        void RefreshPeople() { if (people != null) people.Refresh(); }

        void SaveAsPreset(Widget widget)
        {
            Widget saved = widget.AsPreset();
            string name = WidgetName(saved), free = name;   // without what was written in it
            for (int n = 2; owner.Config.presets.Any(p => p.name == free); n++) free = name + " " + n;
            saved.name = free;
            owner.Config.presets.Add(saved);
            owner.Save();
        }

        void Added(string what)
        {
            addedNote = what;
            owner.KeepAlive();
            Build();
        }

        Button PresetCard(Preset preset)
        {
            var inside = new StackPanel { Width = 168, IsHitTestVisible = false };
            // A dark backdrop stands in for the wallpaper.
            var backdrop = new Border
            {
                Height = 110, CornerRadius = new CornerRadius(6), Background = Theme.Frozen(Color.FromRgb(52, 72, 96)),
                Padding = new Thickness(8), Child = Picture(preset)
            };
            inside.Children.Add(backdrop);
            inside.Children.Add(new TextBlock { Text = preset.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            TextBlock explain = Faint(preset.Name == addedName ? "Added to your desktop." : preset.Explain);
            explain.FontSize = 12;
            explain.Height = 34;
            inside.Children.Add(explain);
            var button = new Button { Content = inside, Padding = new Thickness(6), Margin = new Thickness(4) };
            AutomationProperties.SetName(button, "Add " + preset.Name);
            button.Click += delegate
            {
                owner.Widgets.Add(preset);
                addedName = preset.Name;
                Added("Added " + preset.Name + " to your desktop.");
            };
            return button;
        }

        // The preset as it will look, filled with made-up contents where it would be empty.
        static FrameworkElement Picture(Preset preset)
        {
            try
            {
                Widget w = preset.Make();
                w.scale = 100;
                if (w.kind == "note") w.Set("text", "Call mum on Sunday.\nWater the plants.");
                if (w.kind == "todo") w.Set("items", "1 Make coffee\n0 Answer mail\n0 Go for a walk");
                if (w.kind == "launcher")
                    w.Set("items", string.Join("\n", new[] { "notepad.exe", "calc.exe", "mspaint.exe" }
                        .Select(n => System.IO.Path.Combine(Environment.SystemDirectory, n)).ToArray()));
                if (w.kind == "weather") w.Set("city", "Oslo");
                WidgetKind kind = WidgetCatalog.Of(w.kind);
                Size usual = kind.SizeOf(w);
                Size size = new Size(w.width > 0 ? w.width : usual.Width, w.height > 0 ? w.height : usual.Height);
                WidgetView view = kind.NewView();
                FrameworkElement all = WidgetWindow.Chrome(w, view, new WidgetContext(w), size);
                view.Tick(DateTime.Now);
                return new Viewbox { Child = all, StretchDirection = StretchDirection.DownOnly };
            }
            catch (Exception) { return new TextBlock { Text = preset.Name, Foreground = Brushes.White }; }
        }

        // ---- Changing

        void YourWidgets(StackPanel body)
        {
            if (owner.Config.widgets.Count == 0)
            {
                TextBlock hint = Faint("You have no widgets yet. Choose \"Add widgets\" above.");
                hint.Margin = new Thickness(0, 14, 0, 0);
                body.Children.Add(hint);
                return;
            }
            if (SelectedWidget() == null) widgetId = owner.Config.widgets[0].id;
            StackPanel card = Section(body, "Your widgets");
            var list = widgetList = new ListBox { Style = Res("List"), MaxHeight = 190 };
            AutomationProperties.SetName(list, "Your widgets");
            foreach (Widget w in owner.Config.widgets)
            {
                ListBoxItem item = Option("", null);
                item.Tag = w.id;
                list.Items.Add(item);
                if (w.id == widgetId) list.SelectedItem = item;
            }
            RefreshWidgetLines();
            // The wheel scrolls the page unless the list itself can scroll.
            list.PreviewMouseWheel += (s, e) =>
            {
                var inner = VisualTreeHelper.GetChild(list, 0) as ScrollViewer;
                if (inner == null || inner.ScrollableHeight > 0) return;
                e.Handled = true;
                scroll.ScrollToVerticalOffset(scroll.VerticalOffset - e.Delta * 0.4);
            };
            list.SelectionChanged += delegate
            {
                var item = list.SelectedItem as ListBoxItem;
                if (item == null || (string)item.Tag == widgetId) return;
                CommitName();
                widgetId = (string)item.Tag;
                Dispatcher.BeginInvoke(new Action(Build));
            };
            card.Children.Add(list);
            card.Children.Add(new Border { Height = 8 });
            WidgetDetail(body);
        }

        void WidgetDetail(StackPanel body)
        {
            Widget widget = SelectedWidget();
            if (widget == null) return;
            string id = widget.id;
            WidgetKind kind = WidgetCatalog.Of(widget.kind);
            // The widget may be gone, or replaced by a newer object, by the time something is changed.
            Action<Action<Widget>> change = act =>
            {
                Widget w = owner.Config.widgets.FirstOrDefault(x => x.id == id);
                if (w == null) return;
                act(w);
                owner.Widgets.Changed(w);
                shown = WidgetSignature();
                RefreshWidgetLines();
            };
            Action remove = () =>
            {
                Widget w = SelectedWidget();
                commits.Clear();
                if (w != null) owner.Widgets.Remove(w);
                widgetId = null;
                Build();
            };
            if (kind == null)
            {
                StackPanel odd = Section(body, WidgetName(widget));
                Confirm(odd, "Remove widget", "This version of NeatWindows does not know this kind.", "Remove", "Remove it?", remove);
                return;
            }

            StackPanel card;
            if (kind.Settings.Length > 0)
            {
                card = Section(body, kind.Name);
                if (kind.Id == "discord")
                {
                    Func<string, string> now = key => { Widget w = owner.Config.widgets.FirstOrDefault(x => x.id == id); return w == null ? "" : w.Get(key); };
                    DiscordGuide(card, () => now("app"), v => change(w => w.Set("app", v)), () => now("people"), v => change(w => w.Set("people", v)));
                }
                foreach (WidgetSetting setting in kind.Settings)
                    if (kind.Id == "discord" && setting.Key == "people")
                        Wide(card, setting.Name, setting.Explain, people = new DiscordPeople(owner,
                            () => { Widget w = owner.Config.widgets.FirstOrDefault(x => x.id == id); return w == null ? "" : w.Get("people"); },
                            v => change(w => w.Set("people", v)), commits, true));
                    else SettingRow(card, widget, setting, change);
            }

            card = Section(body, "Showing and looks");
            TextBox own = Field("Name in the list", widget.name ?? "", 220);
            own.MaxLength = 60;
            string was = own.Text;
            Action keep = () =>
            {
                if (own.Text == was) return;
                was = own.Text;
                change(w => w.name = own.Text.Trim().Length == 0 ? null : own.Text.Trim());
            };
            commits.Add(keep);
            own.KeyDown += (o, e) => { if (e.Key == Key.Enter) keep(); };
            own.LostKeyboardFocus += delegate { if (commits.Contains(keep)) keep(); };
            Row(card, "Name in the list", "Optional, to tell widgets apart.", own);
            Row(card, "Show", "Always, or only when the folders show.",
                Choice("Show", new[] { "Always", "With the folders" }, Array.IndexOf(Widget.Shows, widget.show),
                    i => change(w => w.show = Widget.Shows[i])));
            Row(card, "Size", "Of the whole widget.",
                Slider("Widget size", 60, 250, 5, widget.scale, v => v.ToString("0") + " %", v => change(w => w.scale = (int)Math.Round(v))));
            Row(card, "Background", "None puts it straight on the wallpaper.",
                Choice("Background", new[] { "Card", "Solid", "None" }, Array.IndexOf(Widget.Backs, widget.back),
                    i => change(w => w.back = Widget.Backs[i])));
            Row(card, "Background strength", "Of a card. Lower shows more wallpaper.",
                Slider("Background strength", 0, 100, 5, widget.opacity, v => v.ToString("0") + " %", v => change(w => w.opacity = (int)Math.Round(v))));
            Row(card, "Text colour", "Auto follows the theme.",
                Choice("Text colour", new[] { "Auto", "White", "Black" }, Array.IndexOf(Widget.Inks, widget.ink),
                    i => change(w => w.ink = Widget.Inks[i])));
            Wide(card, "Accent colour", "Of this widget.",
                ColourPicker("Widget colour", widget.color, true, c => change(w => w.color = c)));
            CheckBox locked = Toggle("Lock in place", widget.locked);
            Row(card, "Lock in place", "It cannot be dragged or resized.", locked);
            locked.Checked += delegate { change(w => w.locked = true); };
            locked.Unchecked += delegate { change(w => w.locked = false); };
            if (widget.width > 0 || widget.height > 0)
                Row(card, "Reset shape", "You resized it. Go back to the usual width and height.",
                    Button("Reset shape", "Reset", () => { change(w => w.width = w.height = 0); Build(); }));
            Row(card, "Duplicate", "Make another one like it.", Button("Duplicate widget", "Duplicate", () =>
            {
                CommitName();
                Widget w = SelectedWidget();
                if (w != null) widgetId = owner.Widgets.Duplicate(w).id;
                Build();
            }));
            Button preset = Button("Save as preset", "Save", null);
            var saved = (StackPanel)Row(card, "Save as preset", "Keep these choices, to add more like it later.", preset);
            TextBlock done = Faint("Saved. It is under Add widgets, Your presets.");
            done.Visibility = Visibility.Collapsed;
            saved.Children.Add(done);
            preset.Click += delegate
            {
                CommitName();
                Widget w = SelectedWidget();
                if (w == null) return;
                SaveAsPreset(w);
                done.Visibility = Visibility.Visible;
            };
            Confirm(card, "Remove widget", "What is written in it goes too.", "Remove", "Remove this widget and what is written in it?", remove);
        }

        // One choice of a kind of widget, as the row that fits it.
        void SettingRow(StackPanel card, Widget widget, WidgetSetting s, Action<Action<Widget>> change)
        {
            string value = widget.Get(s.Key, s.Default);
            if (s.Type == Setting.Toggle)
            {
                CheckBox box = Toggle(s.Name, widget.Flag(s.Key, s.Default == bool.TrueString));
                Row(card, s.Name, s.Explain, box);
                box.Checked += delegate { change(w => w.Set(s.Key, bool.TrueString)); };
                box.Unchecked += delegate { change(w => w.Set(s.Key, bool.FalseString)); };
            }
            else if (s.Type == Setting.Choice)
                Row(card, s.Name, s.Explain, Choice(s.Name, s.Labels, Math.Max(0, Array.IndexOf(s.Values, value)),
                    i => change(w => w.Set(s.Key, s.Values[i]))));
            else if (s.Type == Setting.Number)
                Row(card, s.Name, s.Explain, Slider(s.Name, s.Min, s.Max, s.Step, widget.Number(s.Key, int.Parse(s.Default), s.Min, s.Max),
                    v => v.ToString("0") + s.Unit, v => change(w => w.Set(s.Key, ((int)Math.Round(v)).ToString()))));
            else TextRow(card, s, value, change);
        }

        // Text, dates, files and folders: saved on Enter or when the field is left.
        void TextRow(StackPanel card, WidgetSetting s, string value, Action<Action<Widget>> change)
        {
            TextBox box = Field(s.Name, value, 220);
            string was = value;
            bool isPath = s.Type == Setting.File || s.Type == Setting.Folder;
            TextBlock problem = Faint(isPath ? "That is not a valid path." : "That is not a date. Write it as 2027-06-01.");
            problem.SetResourceReference(TextBlock.ForegroundProperty, "Warn");
            DateTime date;
            Func<bool> bad = () => isPath ? box.Text.Trim().Trim('"').IndexOfAny(System.IO.Path.GetInvalidPathChars()) >= 0
                : s.Type == Setting.Date && box.Text.Trim().Length > 0 && !CountdownView.Target(box.Text, false, DateTime.Now, out date);
            problem.Visibility = bad() ? Visibility.Visible : Visibility.Collapsed;
            Action commit = () =>
            {
                if (box.Text == was) return;
                was = box.Text;
                problem.Visibility = bad() ? Visibility.Visible : Visibility.Collapsed;
                // A path copied with "Copy as path" comes in quotes.
                change(w => w.Set(s.Key, s.Type == Setting.File || s.Type == Setting.Folder ? box.Text.Trim().Trim('"') : box.Text.Trim()));
            };
            commits.Add(commit);
            box.KeyDown += (o, e) => { if (e.Key == Key.Enter) commit(); };
            box.LostKeyboardFocus += delegate { if (commits.Contains(commit)) commit(); };
            if (s.Type != Setting.File && s.Type != Setting.Folder)
            {
                var row = (StackPanel)Row(card, s.Name, s.Explain, box);
                row.Children.Add(problem);
                return;
            }
            Button browse = Button("Browse: " + s.Name, "Browse...", () =>
            {
                string picked = null;
                if (s.Type == Setting.File)
                {
                    var dialog = new Microsoft.Win32.OpenFileDialog { Title = s.Name, Filter = s.Key == "script" ? "Scripts|*.ps1;*.bat;*.cmd" : "Text files|*.txt;*.md;*.log;*.csv;*.json|All files|*.*" };
                    if (dialog.ShowDialog(this) == true) picked = dialog.FileName;
                }
                else
                    using (var dialog = new Forms.FolderBrowserDialog { Description = "The folder with the pictures", ShowNewFolderButton = false })
                        if (dialog.ShowDialog() == Forms.DialogResult.OK) picked = dialog.SelectedPath;
                if (picked == null) return;
                box.Text = picked;
                commit();
            });
            browse.Margin = new Thickness(8, 0, 0, 0);
            var both = new DockPanel();
            DockPanel.SetDock(browse, Dock.Right);
            both.Children.Add(browse);
            box.Width = double.NaN;
            both.Children.Add(box);
            var whole = new StackPanel();
            whole.Children.Add(both);
            whole.Children.Add(problem);
            Wide(card, s.Name, s.Explain, whole);
        }
    }
}
