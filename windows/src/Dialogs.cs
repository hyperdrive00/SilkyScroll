using System;
using System.Drawing;
using System.Windows.Forms;

namespace SilkyScroll
{
    // Small, plain dialogs. Both choices always look the same and nothing is ticked that the user did not choose.
    internal class SimpleDialog : Form
    {
        protected readonly TableLayoutPanel body = new TableLayoutPanel();
        protected readonly FlowLayoutPanel buttons = new FlowLayoutPanel();
        protected readonly int em;

        protected SimpleDialog(string title)
        {
            Text = title;
            Font = L.UiFont();
            em = Font.Height;
            Icon = IconArt.MakeIcon(32, true);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(em, em, em, em / 2);

            body.ColumnCount = 1;
            body.AutoSize = true;
            body.Dock = DockStyle.Fill;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.AutoSize = true;
            buttons.Dock = DockStyle.Fill;
            buttons.Margin = new Padding(0, em / 2, 0, 0);

            TableLayoutPanel outer = new TableLayoutPanel();
            outer.ColumnCount = 1;
            outer.AutoSize = true;
            outer.Dock = DockStyle.Fill;
            outer.Controls.Add(body, 0, 0);
            outer.Controls.Add(buttons, 0, 1);
            Controls.Add(outer);
        }

        protected Label AddText(string text, bool bold = false, bool gray = false)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.MaximumSize = new Size(em * 30, 0);
            l.Margin = new Padding(0, 0, 0, em / 2);
            if (bold) l.Font = new Font(Font.FontFamily, Font.Size * 1.15f, FontStyle.Bold);
            if (gray) l.ForeColor = SystemColors.GrayText;
            body.Controls.Add(l);
            return l;
        }

        protected CheckBox AddCheck(string text)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            c.MaximumSize = new Size(em * 30, 0);
            c.Margin = new Padding(0, 2, 0, em / 2);
            body.Controls.Add(c);
            return c;
        }

        protected Button AddButton(string text, DialogResult result)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.MinimumSize = new Size(em * 7, 0);
            b.DialogResult = result;
            buttons.Controls.Add(b); // right to left: add the rightmost first
            return b;
        }
    }

    // First start from outside the install folder: install, or just run from here. Asked once.
    internal sealed class InstallDialog : SimpleDialog
    {
        readonly CheckBox startup;
        public bool StartWithWindows { get { return startup.Checked; } }

        // fromSettings: opened with the Install button in Settings, so the other choice is simply Cancel.
        public InstallDialog(bool fromSettings = false) : base(L.T("Install SilkyScroll"))
        {
            if (fromSettings) StartPosition = FormStartPosition.CenterParent;
            AddText(L.T("Install SilkyScroll for this Windows user?"), true);
            AddText(L.F("Installing copies the program (one small file) to:\n{0}\nand adds SilkyScroll to the Start menu and to Windows Settings → Apps, so you can uninstall it like any other app. No administrator rights are needed.", Installer.InstallDir));
            AddText(L.F("Your settings are saved in:\n{0}", Settings.FolderPath));
            startup = AddCheck(L.T("Start SilkyScroll when Windows starts (in the tray, without a window)"));
            try { startup.Checked = Startup.IsEnabled(); } catch { } // an existing choice is kept; a new install starts unticked
            AddText(L.T("You can change this, install later, or uninstall at any time in Settings → General."), false, true);
            Button run = AddButton(fromSettings ? L.T("Cancel") : L.T("Run without installing"), DialogResult.No);
            Button install = AddButton(L.T("Install"), DialogResult.Yes);
            AcceptButton = install;
            CancelButton = run; // closing the dialog just runs it from here
        }
    }

    // Uninstall: says exactly what is removed; deleting the settings is a separate, unticked choice.
    internal sealed class UninstallDialog : SimpleDialog
    {
        readonly CheckBox deleteSettings;
        public bool DeleteSettings { get { return deleteSettings.Checked; } }

        public UninstallDialog() : base(L.T("Uninstall SilkyScroll"))
        {
            AddText(L.T("Uninstall SilkyScroll?"), true);
            AddText(L.F("This closes SilkyScroll and removes:\n• the program: {0}\n• the Start menu shortcut\n• the start-with-Windows entry\n• the entry in Windows Settings → Apps\nScrolling goes back to how Windows normally does it.", Installer.InstallDir));
            deleteSettings = AddCheck(L.F("Also delete my settings and saved profiles ({0}). They go to the Recycle Bin.", Settings.FolderPath));
            // Profiles in a folder of the user's own (for example one that syncs between PCs) are never deleted.
            if (Profiles.CustomFolder.Length > 0) AddText(L.F("Your profiles in {0} are kept.", Profiles.Folder), false, true);
            Label keep = AddText(L.T("If you keep them, installing SilkyScroll again later brings your settings back."), false, true);
            deleteSettings.CheckedChanged += delegate { keep.Visible = !deleteSettings.Checked; };
            Button cancel = AddButton(L.T("Cancel"), DialogResult.Cancel);
            AddButton(L.T("Uninstall"), DialogResult.OK);
            CancelButton = cancel;
            ActiveControl = cancel;
        }
    }

    // Unapplied changes: apply them, discard them, or go back. Yes = apply, No = discard, Cancel = keep editing.
    internal sealed class PendingChangesDialog : SimpleDialog
    {
        public PendingChangesDialog(string question) : base("SilkyScroll")
        {
            StartPosition = FormStartPosition.CenterParent;
            AddText(question, true);
            AddText(L.T("Your changes are only previewed in the SilkyScroll window until you apply them."), false, true);
            Button keep = AddButton(L.T("Keep editing"), DialogResult.Cancel);
            AddButton(L.T("Discard changes"), DialogResult.No);
            Button apply = AddButton(L.T("Apply"), DialogResult.Yes);
            AcceptButton = apply;
            CancelButton = keep;
        }
    }

    // Asks for a name; shows what is wrong with it as you type.
    internal sealed class NamePrompt : SimpleDialog
    {
        readonly TextBox box = new TextBox();
        readonly Label problemLabel;
        readonly Func<string, string> problem;
        readonly Button ok;
        public string Value { get { return box.Text.Trim(); } }

        NamePrompt(string title, string label, string initial, Func<string, string> problem) : base(title)
        {
            this.problem = problem;
            StartPosition = FormStartPosition.CenterParent;
            AddText(label);
            box.Text = initial ?? "";
            box.Width = em * 22;
            box.Margin = new Padding(0, 0, 0, 4);
            body.Controls.Add(box);
            problemLabel = AddText("");
            problemLabel.ForeColor = Color.FromArgb(190, 50, 30);
            Button cancel = AddButton(L.T("Cancel"), DialogResult.Cancel);
            ok = AddButton(L.T("OK"), DialogResult.OK);
            AcceptButton = ok;
            CancelButton = cancel;
            box.TextChanged += delegate { Validate(); };
            Shown += delegate { box.SelectAll(); box.Focus(); };
            Validate();
        }

        new void Validate()
        {
            string p = problem(box.Text);
            problemLabel.Text = box.Text.Trim().Length == 0 ? "" : (p ?? "");
            ok.Enabled = p == null;
        }

        public static string Ask(IWin32Window owner, string title, string label, string initial, Func<string, string> problem)
        {
            using (NamePrompt p = new NamePrompt(title, label, initial, problem))
                return p.ShowDialog(owner) == DialogResult.OK ? p.Value : null;
        }
    }
}
