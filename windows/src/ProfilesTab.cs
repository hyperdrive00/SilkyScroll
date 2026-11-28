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
        readonly Button load, saveNew, update, rename, delete, export, openFolder;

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
            openFolder = Add(row2, L.T("Open folder"), OpenFolder);
            Info.Set(tips, L.T("Opens your profiles folder. To keep your profiles in another folder, for example one that syncs between PCs, save a profile there."), saveNew);
            Info.Set(tips, L.T("Replace the selected profile with your current settings."), update);
            Info.Set(tips, L.T("Moves the profile to the Recycle Bin."), delete);
            Info.Set(tips, L.T("Load a profile file, for example one exported on another PC or a Mac. A file from another folder is copied into your profiles folder."), importButton);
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
            Info.Set(tips, L.F("Profiles are small text files in {0}. An exported profile also works in SilkyScroll for Mac.", Profiles.Folder), openFolder);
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

        static string Filter { get { return L.T("SilkyScroll profile (*.ini)") + "|*.ini"; } }

        // Open and save dialogs start in the profiles folder. When that is a folder of the user's own, the default
        // folder is in the dialog's side bar, so it is easy to go back.
        static void InProfilesFolder(FileDialog d)
        {
            string folder = Profiles.Folder;
            try { Directory.CreateDirectory(folder); }
            catch { folder = Profiles.DefaultFolder; } // for example a drive that is not plugged in
            try
            {
                Directory.CreateDirectory(folder);
                d.InitialDirectory = folder;
                if (!Profiles.SameFolder(folder, Profiles.DefaultFolder))
                {
                    Directory.CreateDirectory(Profiles.DefaultFolder);
                    d.CustomPlaces.Add(Profiles.DefaultFolder);
                }
            }
            catch { }
        }

        // A Save dialog in the profiles folder. Saving in another folder keeps profiles there from now on.
        void SaveNew()
        {
            if (!ensureApplied()) return;
            string suggestion = L.T("My profile");
            for (int i = 2; Profiles.Exists(suggestion); i++) suggestion = L.F("My profile {0}", i);
            string file;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Title = L.T("Save profile");
                d.Filter = Filter;
                d.DefaultExt = "ini";
                d.AddExtension = true;
                d.OverwritePrompt = true;
                d.FileName = suggestion;
                InProfilesFolder(d);
                while (true)
                {
                    if (d.ShowDialog(owner) != DialogResult.OK) return;
                    string problem = Profiles.Problem(ProfileName(d.FileName));
                    if (problem == null) break;
                    MessageBox.Show(owner, problem, owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    d.FileName = suggestion;
                }
                file = d.FileName;
            }
            string name = ProfileName(file), folder = Path.GetDirectoryName(Path.GetFullPath(file));
            string path = Path.Combine(folder, name + ".ini");
            // The dialog already asked about replacing the file it showed; ask again only if the name was tidied up.
            if (!string.Equals(path, file, StringComparison.OrdinalIgnoreCase) && File.Exists(path)
                && MessageBox.Show(owner, L.F("A profile named \"{0}\" already exists. Replace it?", name), owner.Text,
                                   MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            Settings s = app.SavedSettings.Clone();
            string oldFolder = Profiles.Folder;
            bool moving = !Profiles.SameFolder(folder, oldFolder);
            List<string> others = new List<string>();
            bool bring = false;
            if (moving)
            {
                foreach (string n in Profiles.Names()) if (!string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) others.Add(n);
                if (others.Count > 0)
                {
                    DialogResult r = MessageBox.Show(owner,
                        L.F("From now on, SilkyScroll keeps your profiles in:\n{0}\n\nMove your other profiles ({1}) there too? If you choose No, they stay in {2} and are not listed.", folder, others.Count, oldFolder),
                        owner.Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (r == DialogResult.Cancel) return;
                    bring = r == DialogResult.Yes;
                }
            }
            if (!Try(() => Profiles.SaveTo(path, app.SavedSettings))) return;
            if (moving)
            {
                s.ProfilesFolder = Profiles.SettingFor(folder);
                if (bring)
                {
                    List<string> stayed = Profiles.Move(others, oldFolder, folder);
                    if (stayed.Count > 0)
                        MessageBox.Show(owner, L.F("{0} profiles were not moved, because the new folder already has profiles with those names: {1}. They are still in {2}.",
                                                   stayed.Count, string.Join(", ", stayed.ToArray()), oldFolder),
                                        owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            s.ActiveProfile = name;
            Changed(s);
        }

        // The profile name for a file: its name without ".ini".
        static string ProfileName(string file)
        {
            string n = Path.GetFileName(file);
            if (n.EndsWith(".ini", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            return n.Trim();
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

        // An Open dialog in the profiles folder. The chosen profile is loaded; one from another folder is copied in first.
        void Import()
        {
            if (!ensureApplied()) return;
            string file;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = L.T("Import a profile");
                d.Filter = Filter + "|" + L.T("All files") + "|*.*";
                InProfilesFolder(d);
                if (d.ShowDialog(owner) != DialogResult.OK) return;
                file = d.FileName;
            }
            string name = null;
            if (Profiles.SameFolder(Path.GetDirectoryName(file), Profiles.Folder) && file.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
                name = Path.GetFileNameWithoutExtension(file); // already one of the saved profiles
            else if (!Try(() => name = Profiles.Import(file, n =>
                         MessageBox.Show(owner, L.F("A profile named \"{0}\" already exists. Replace it?", n), owner.Text,
                                         MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes))) return;
            if (name == null) return;
            if (!app.LoadProfile(name))
                MessageBox.Show(owner, L.F("Could not load the profile \"{0}\".", name), owner.Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            reload(app.SavedSettings);
            foreach (ListViewItem it in list.Items) it.Selected = string.Equals((string)it.Tag, name, StringComparison.OrdinalIgnoreCase);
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
