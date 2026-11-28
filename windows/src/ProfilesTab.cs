using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SilkyScroll
{
    // The Profiles tab: save the current mouse and knob settings under a name, switch between saved profiles,
    // rename, delete (to the Recycle Bin), and share them as files.
    internal sealed class ProfilesTab
    {
        public readonly TabPage Page;
        readonly TrayApp app;
        readonly Form owner;
        readonly Action<Settings> reload; // refreshes the whole settings window after a change
        readonly Func<bool> ensureApplied; // asks to apply or discard unapplied edits first; false = cancelled
        readonly ListView list;
        readonly Label status;
        readonly ToolTip tips;
        readonly Button load, saveNew, update, rename, delete, export;

        public ProfilesTab(TrayApp app, Metrics m, Form owner, Action<Settings> reload, Func<bool> ensureApplied)
        {
            this.app = app;
            this.owner = owner;
            this.reload = reload;
            this.ensureApplied = ensureApplied;
            Page = new TabPage(L.T("Profiles"));
            Page.UseVisualStyleBackColor = false;
            Page.BackColor = SystemColors.Window;
            FlowLayoutPanel flow = SettingsForm.Flow();
            Page.Controls.Add(flow);

            status = new Label();
            status.AutoSize = true;
            status.MaximumSize = new Size(m.SectionWidth - m.Em * 2, 0);
            status.Margin = new Padding(3, 4, 3, 6);
            status.Font = new Font(owner.Font, FontStyle.Bold);
            flow.Controls.Add(Info.With(status, L.T("A profile saves your scrolling settings under a name, so you can switch between them, for example \"Work\" and \"Gaming\". Switch here or from the tray icon menu. Language, startup and the other General options are not part of a profile. Profiles are optional: your applied settings are always kept."), m.Tips, m.Em));
            tips = m.Tips;

            list = new ListView();
            list.View = View.Details;
            list.FullRowSelect = true;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.Columns.Add(L.T("Profile"), m.Em * 16);
            list.Columns.Add(L.T("Saved"), m.Em * 11);
            list.Width = m.SectionWidth;
            list.Height = m.Em * 12;
            list.Margin = new Padding(3, 2, 3, 6);
            list.SelectedIndexChanged += delegate { UpdateButtons(); };
            list.DoubleClick += delegate { Load(); };
            flow.Controls.Add(list);

            FlowLayoutPanel row1 = Row(), row2 = Row();
            load = Add(row1, L.T("Load"), Load);
            saveNew = Add(row1, L.T("Save current as new…"), SaveNew);
            update = Add(row1, L.T("Update with current settings"), Update);
            rename = Add(row2, L.T("Rename…"), Rename);
            delete = Add(row2, L.T("Delete…"), Delete);
            Button importButton = Add(row2, L.T("Import…"), Import);
            export = Add(row2, L.T("Export…"), Export);
            Button folder = Add(row2, L.T("Open folder"), OpenFolder);
            Info.Set(tips, L.F("Profiles are small text files in {0}. An exported profile also works in SilkyScroll for Mac.", Profiles.Folder), folder);
            Info.Set(tips, L.T("Replace the selected profile with your current settings."), update);
            Info.Set(tips, L.T("Moves the profile to the Recycle Bin."), delete);
            Info.Set(tips, L.T("Add a profile file, for example one exported on another PC or a Mac."), importButton);
            flow.Controls.Add(row1);
            flow.Controls.Add(row2);
        }

        static FlowLayoutPanel Row()
        {
            FlowLayoutPanel r = new FlowLayoutPanel();
            r.AutoSize = true;
            r.WrapContents = true;
            r.Margin = new Padding(0, 0, 0, 2);
            return r;
        }

        static Button Add(FlowLayoutPanel row, string text, Action click)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.Click += delegate { click(); };
            row.Controls.Add(b);
            return b;
        }

        string Selected { get { return list.SelectedItems.Count > 0 ? (string)list.SelectedItems[0].Tag : null; } }

        // Fills the list and the status line from the current settings.
        public void Show(Settings s)
        {
            string keep = Selected ?? s.ActiveProfile;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (string name in Profiles.Names())
            {
                bool active = string.Equals(name, s.ActiveProfile, StringComparison.OrdinalIgnoreCase);
                ListViewItem it = new ListViewItem(active ? name + "  " + L.T("(active)") : name);
                it.Tag = name;
                DateTime when = File.GetLastWriteTime(Profiles.PathOf(name));
                it.SubItems.Add(when.ToString("g"));
                if (active) it.Font = new Font(list.Font, FontStyle.Bold);
                list.Items.Add(it);
                if (string.Equals(name, keep, StringComparison.OrdinalIgnoreCase)) it.Selected = true;
            }
            list.EndUpdate();
            ShowStatus(s);
            UpdateButtons();
        }

        public void ShowStatus(Settings s)
        {
            string text;
            if (s.ActiveProfile.Length == 0 || !Profiles.Exists(s.ActiveProfile))
                text = Profiles.Names().Count == 0 ? L.T("No saved profiles yet. Click \"Save current as new…\" to make one.")
                                                   : L.T("No profile is active.");
            else if (Profiles.Matches(s.ActiveProfile, s))
                text = L.F("Active profile: {0} (same as your current settings).", s.ActiveProfile);
            else
                text = L.F("Active profile: {0}. You changed settings since; click \"Update with current settings\" to keep them in this profile.", s.ActiveProfile);
            if (status.Text != text) status.Text = text;
        }

        void UpdateButtons()
        {
            bool sel = Selected != null;
            load.Enabled = update.Enabled = rename.Enabled = delete.Enabled = export.Enabled = sel;
        }

        void Changed(Settings s)
        {
            app.Apply(s);
            reload(s);
        }

        void Load()
        {
            string name = Selected;
            if (name == null || !ensureApplied()) return;
            if (!app.LoadProfile(name))
                MessageBox.Show(owner, L.F("Could not load the profile \"{0}\".", name), owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            reload(app.SavedSettings);
        }

        string NewNameProblem(string name, string except)
        {
            string p = Profiles.Problem(name);
            if (p != null) return p;
            name = name.Trim();
            if (Profiles.Exists(name) && !string.Equals(name, except, StringComparison.OrdinalIgnoreCase))
                return L.T("A profile with this name already exists.");
            return null;
        }

        void SaveNew()
        {
            if (!ensureApplied()) return;
            string suggestion = L.T("My profile");
            for (int i = 2; Profiles.Exists(suggestion); i++) suggestion = L.F("My profile {0}", i);
            string name = NamePrompt.Ask(owner, L.T("Save profile"), L.T("Name for the new profile:"), suggestion, n => NewNameProblem(n, null));
            if (name == null) return;
            if (!Try(() => Profiles.Save(name, app.SavedSettings))) return;
            Settings s = app.SavedSettings.Clone();
            s.ActiveProfile = name;
            Changed(s);
        }

        void Update()
        {
            string name = Selected;
            if (name == null || !ensureApplied()) return;
            if (MessageBox.Show(owner, L.F("Replace the settings saved in \"{0}\" with your current settings?", name), owner.Text,
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (!Try(() => Profiles.Save(name, app.SavedSettings))) return;
            Settings s = app.SavedSettings.Clone();
            s.ActiveProfile = name;
            Changed(s);
        }

        void Rename()
        {
            string name = Selected;
            if (name == null) return;
            string to = NamePrompt.Ask(owner, L.T("Rename profile"), L.T("New name:"), name, n => NewNameProblem(n, name));
            if (to == null || to == name) return;
            if (!Try(() => Profiles.Rename(name, to))) return;
            Settings s = app.SavedSettings.Clone();
            if (string.Equals(s.ActiveProfile, name, StringComparison.OrdinalIgnoreCase)) s.ActiveProfile = to;
            Changed(s);
        }

        void Delete()
        {
            string name = Selected;
            if (name == null) return;
            if (MessageBox.Show(owner, L.F("Delete the profile \"{0}\"? It goes to the Recycle Bin, so you can restore it from there.", name), owner.Text,
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            if (!Try(() => Profiles.Delete(name))) return;
            Settings s = app.SavedSettings.Clone();
            if (string.Equals(s.ActiveProfile, name, StringComparison.OrdinalIgnoreCase)) s.ActiveProfile = "";
            Changed(s);
        }

        void Import()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = L.T("Import a profile");
                d.Filter = L.T("SilkyScroll profile (*.ini)") + "|*.ini|" + L.T("All files") + "|*.*";
                if (d.ShowDialog(owner) != DialogResult.OK) return;
                string name = null;
                if (!Try(() => name = Profiles.Import(d.FileName, n =>
                    MessageBox.Show(owner, L.F("A profile named \"{0}\" already exists. Replace it?", n), owner.Text,
                                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes))) return;
                if (name == null) return;
                reload(app.SavedSettings);
                foreach (ListViewItem it in list.Items) it.Selected = string.Equals((string)it.Tag, name, StringComparison.OrdinalIgnoreCase);
            }
        }

        void Export()
        {
            string name = Selected;
            if (name == null) return;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = L.T("Export a profile");
                d.FileName = name + ".ini";
                d.Filter = L.T("SilkyScroll profile (*.ini)") + "|*.ini";
                if (d.ShowDialog(owner) != DialogResult.OK) return;
                Try(() => Profiles.Export(name, d.FileName));
            }
        }

        void OpenFolder()
        {
            Try(() =>
            {
                Directory.CreateDirectory(Profiles.Folder);
                Process.Start("explorer.exe", "\"" + Profiles.Folder + "\"");
            });
        }

        bool Try(Action a)
        {
            try { a(); return true; }
            catch (Exception ex)
            {
                MessageBox.Show(owner, ex.Message, owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }
    }
}
