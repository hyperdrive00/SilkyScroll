using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SilkyScroll
{
    // A slider with its current value shown to the right. Works in steps of `step`.
    internal sealed class SliderRow
    {
        public readonly TrackBar Bar = new TrackBar();
        public readonly Label Value = new Label();
        readonly double scale;
        readonly Func<double, string> format;

        public SliderRow(double min, double max, double step, Func<double, string> format, EventHandler changed)
        {
            scale = 1.0 / step;
            this.format = format;
            Bar.Minimum = (int)Math.Round(min * scale);
            Bar.Maximum = (int)Math.Round(max * scale);
            Bar.SmallChange = 1;
            Bar.LargeChange = Math.Max(1, (Bar.Maximum - Bar.Minimum) / 10);
            Bar.TickFrequency = Math.Max(1, (Bar.Maximum - Bar.Minimum) / 10);
            Bar.AutoSize = false;
            Bar.BackColor = SystemColors.Window; // same as the tab page, so no grey box around the slider
            Bar.Dock = DockStyle.Fill;
            Bar.Margin = new Padding(0, 2, 0, 0);
            Value.AutoSize = false;
            Value.Dock = DockStyle.Fill;
            Value.TextAlign = ContentAlignment.MiddleRight;
            Value.Margin = new Padding(0, 0, 4, 0);
            Bar.ValueChanged += delegate { Value.Text = format(Get()); };
            Bar.ValueChanged += changed;
        }

        public double Get() { return Bar.Value / scale; }

        public void Set(double v)
        {
            int i = (int)Math.Round(v * scale);
            Bar.Value = Math.Min(Math.Max(i, Bar.Minimum), Bar.Maximum);
            Value.Text = format(Get());
        }

        public bool Enabled { set { Bar.Enabled = value; Value.Enabled = value; } }
    }

    // A titled box with rows of: label | control | value.
    internal sealed class Section
    {
        public readonly GroupBox Box = new GroupBox();
        readonly TableLayoutPanel grid = new TableLayoutPanel();
        readonly int rowHeight;
        public ToolTip Tips;
        public int Em = 16;

        public Section(string title, int width, int labelWidth, int valueWidth, int rowHeight)
        {
            this.rowHeight = rowHeight;
            Box.Text = title;
            Box.AutoSize = true;
            Box.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Box.Padding = new Padding(10, 2, 8, 6);
            Box.Margin = new Padding(0, 0, 0, 8);
            Box.MinimumSize = new Size(width, 0);
            Box.MaximumSize = new Size(width, 0);
            grid.ColumnCount = 3;
            grid.AutoSize = true;
            grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grid.Dock = DockStyle.Fill;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, labelWidth));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, valueWidth));
            Box.Controls.Add(grid);
        }

        int NewRow(SizeType type, float height)
        {
            int r = grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(type, height));
            return r;
        }

        // tip: shown when you hover the label, the slider or the value.
        public void Slider(string label, SliderRow s, string tip = null)
        {
            int r = NewRow(SizeType.Absolute, rowHeight);
            Label l = new Label();
            l.Text = label;
            l.Dock = DockStyle.Fill;
            l.TextAlign = ContentAlignment.MiddleLeft;
            if (tip != null) { l.Cursor = Cursors.Help; Info.Set(Tips, tip, l, s.Bar, s.Value); }
            grid.Controls.Add(l, 0, r);
            grid.Controls.Add(s.Bar, 1, r);
            grid.Controls.Add(s.Value, 2, r);
        }

        // An option with an (i) icon after it that explains it.
        public void FullInfo(Control c, string tip) { Full(Info.With(c, tip, Tips, Em)); }

        public void Row(string label, Control c, string tip = null)
        {
            if (tip != null)
            {
                // the control fills the row, the (i) sits at its end
                TableLayoutPanel cell = new TableLayoutPanel();
                cell.ColumnCount = 2;
                cell.RowCount = 1;
                cell.AutoSize = true;
                cell.Margin = new Padding(0, 0, 4, 0);
                cell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                cell.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                c.Dock = DockStyle.Fill;
                c.Margin = new Padding(0, 3, 2, 3);
                cell.Controls.Add(c, 0, 0);
                cell.Controls.Add(new InfoIcon(tip, Tips, Em), 1, 0);
                Info.Set(Tips, tip, c);
                c = cell;
            }
            int r = NewRow(SizeType.AutoSize, 0);
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(3, 7, 3, 3);
            grid.Controls.Add(l, 0, r);
            c.Dock = DockStyle.Fill;
            if (tip == null) c.Margin = new Padding(0, 3, 4, 3);
            grid.Controls.Add(c, 1, r);
            grid.SetColumnSpan(c, 2);
        }

        public void Full(Control c)
        {
            int r = NewRow(SizeType.AutoSize, 0);
            grid.Controls.Add(c, 0, r);
            grid.SetColumnSpan(c, 3);
        }
    }

    // One tab of settings for a device (mouse or knob).
    internal sealed class DeviceTab
    {
        public readonly TabPage Page;
        readonly bool knob;
        readonly CheckBox on, smoothOn, reverse, glideOn;
        readonly SliderRow lines, smooth, start, full, top, need, clicks, longest, glideShort, glideLong, glideFast, glideSpeed;
        readonly CurveView curve;
        readonly Label detect, liveScroll, liveGlide, knobInput;
        readonly Button record;

        public DeviceTab(bool knob, Metrics m, EventHandler changed, Action<bool> calibrate, Action recordKnob = null)
        {
            this.knob = knob;
            Page = new TabPage(L.T(knob ? "Knob" : "Mouse"));
            Page.UseVisualStyleBackColor = false;
            Page.BackColor = SystemColors.Window;

            FlowLayoutPanel flow = SettingsForm.Flow();
            Page.Controls.Add(flow);

            // Header: on/off switch on the left, Calibrate on the right.
            TableLayoutPanel head = new TableLayoutPanel();
            head.ColumnCount = 2;
            head.AutoSize = true;
            head.Width = m.SectionWidth;
            head.MinimumSize = new Size(m.SectionWidth, 0);
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.Margin = new Padding(0, 0, 0, knob ? 0 : 6);
            on = SettingsForm.Check(L.T(knob ? "SilkyScroll handles the knob" : "SilkyScroll handles the mouse wheel"), changed);
            on.Font = new Font(on.Font, FontStyle.Bold);
            on.Anchor = AnchorStyles.Left;
            Button cal = new Button();
            cal.Text = L.T("Calibrate…");
            cal.AutoSize = true;
            cal.Anchor = AnchorStyles.Right;
            cal.Click += delegate { calibrate(knob); };
            head.Controls.Add(on, 0, 0);
            head.Controls.Add(cal, 1, 0);
            flow.Controls.Add(head);
            if (knob)
            {
                // What the knob sends (recorded), with Record, and whether it was seen lately.
                Section k = m.NewSection(L.T("Knob input"));
                knobInput = new Label();
                knobInput.AutoSize = true;
                knobInput.Margin = new Padding(3, 7, 3, 3);
                record = new Button();
                record.Text = L.T("Record…");
                record.AutoSize = true;
                record.Enabled = recordKnob != null;
                record.Click += delegate { if (recordKnob != null) recordKnob(); };
                Info.Set(m.Tips, L.T("Turn the knob up, then down: SilkyScroll learns what your knob sends (wheel notches from its own device, or two keys). It only listens and never changes the knob or its software."), record);
                FlowLayoutPanel row = new FlowLayoutPanel();
                row.AutoSize = true;
                row.WrapContents = false;
                row.Margin = new Padding(0);
                row.Controls.Add(knobInput);
                row.Controls.Add(record);
                k.Full(row);
                detect = SettingsForm.Hint("", m.SectionWidth - 30);
                k.Full(detect);
                flow.Controls.Add(k.Box);
            }

            // Scrolling
            Section a = m.NewSection(L.T("Scrolling"));
            lines = new SliderRow(0.5, 20, 0.5, v => L.F("{0:0.#} lines", v), changed);
            a.Slider(L.T("Lines per click"), lines, L.T("How far one slow click scrolls."));
            // Smoothing is its own choice: off, each click lands at once (boost and glide still work,
            // and a glide is always smooth).
            smoothOn = SettingsForm.Check(L.T("Smooth each click"), changed);
            a.FullInfo(smoothOn, L.T("Off: each click lands at once. Speed boost and glide still work, and a glide is always smooth."));
            smooth = new SliderRow(10, 400, 10, v => L.F("{0:0} ms", v), changed);
            a.Slider(L.T("Smoothness"), smooth, L.T("How long each click takes to scroll its distance. Longer feels softer, shorter feels snappier."));
            reverse = SettingsForm.Check(L.T("Reverse direction"), changed);
            a.Full(reverse);
            flow.Controls.Add(a.Box);

            // Speed boost
            Section b = m.NewSection(L.T("Speed boost"));
            start = new SliderRow(1, knob ? 60 : 150, 1, v => L.F("{0:0} clicks/s", v), changed);
            b.Slider(L.T("Starts at"), start, L.T("Below this speed every click scrolls the normal distance. Above it, the faster you scroll, the farther each click goes."));
            full = new SliderRow(knob ? 5 : 10, knob ? 80 : 300, knob ? 1 : 5, v => L.F("{0:0} clicks/s", v), changed);
            b.Slider(L.T("Full boost at"), full, L.T("At this speed and above, each click gets the top boost."));
            top = new SliderRow(1, 10, 0.5, v => v <= 1 ? L.T("off") : L.F("×{0:0.#}", v), changed);
            b.Slider(L.T("Top boost"), top, L.T("The most a fast click is multiplied by. ×1 turns the boost off."));
            curve = new CurveView();
            curve.MaxSpeed = knob ? 80 : 300;
            curve.TickStep = knob ? 10 : 50;
            curve.Height = m.Em * 6;
            curve.Dock = DockStyle.Fill;
            curve.Margin = new Padding(3, 6, 4, 2);
            b.Full(curve);
            liveScroll = SettingsForm.Hint("", m.SectionWidth - 30);
            liveScroll.ForeColor = SystemColors.ControlText;
            b.Full(liveScroll);
            flow.Controls.Add(b.Box);

            // Glide
            Section c = m.NewSection(L.T("Glide"));
            glideOn = SettingsForm.Check(L.T(knob ? "Keep scrolling briefly after a fast spin" : "Keep scrolling briefly after a fast flick"), changed);
            c.FullInfo(glideOn, L.T(knob
                ? "Only a short, quick spin glides; spinning fast for longer than \"Max spin length\" is continuous scrolling: boost only, and it stops when you stop. The faster the spin, the longer the glide: from \"Shortest glide\" just over the bar to \"Longest glide\" at \"Longest glide at\". Turn one click the other way to stop a glide."
                : "Only a short, quick flick glides; scrolling fast for longer than \"Max flick length\" is continuous scrolling: boost only, and it stops when you stop. The faster the flick, the longer the glide: from \"Shortest glide\" just over the bar to \"Longest glide\" at \"Longest glide at\". Scroll one click the other way to stop a glide."));
            need = new SliderRow(knob ? 5 : 10, knob ? 80 : 300, knob ? 1 : 5, v => L.F("{0:0} clicks/s", v), changed);
            c.Slider(L.T(knob ? "Spin needed" : "Flick needed"), need, L.T(knob ? "How fast a spin must be to glide." : "How fast a flick must be to glide."));
            clicks = new SliderRow(2, 12, 1, v => L.F("{0:0} clicks", v), changed);
            c.Slider(L.T("Clicks needed"), clicks, L.T(knob ? "How many quick clicks in a row a spin needs to glide." : "How many quick clicks in a row a flick needs to glide."));
            longest = new SliderRow(knob ? 50 : 20, knob ? 1500 : 1000, 10, v => L.F("{0:0} ms", v), changed);
            c.Slider(L.T(knob ? "Max spin length" : "Max flick length"), longest, L.T("Fast scrolling that lasts longer than this is continuous scrolling: boost only, no glide."));
            glideShort = new SliderRow(0.1, 3.0, 0.05, v => L.F("{0:0.00} s", v), changed);
            c.Slider(L.T("Shortest glide"), glideShort, L.T(knob ? "Glide time for a spin that is just fast enough to glide." : "Glide time for a flick that is just fast enough to glide."));
            glideLong = new SliderRow(0.1, 6.0, 0.05, v => L.F("{0:0.00} s", v), changed);
            c.Slider(L.T("Longest glide"), glideLong, L.T(knob ? "Glide time for your fastest spins." : "Glide time for your fastest flicks."));
            glideFast = new SliderRow(knob ? 10 : 20, knob ? 120 : 400, knob ? 1 : 5, v => L.F("{0:0} clicks/s", v), changed);
            c.Slider(L.T("Longest glide at"), glideFast, L.T(knob ? "Spin speed that gets the longest glide. Slower spins glide for less time." : "Flick speed that gets the longest glide. Slower flicks glide for less time."));
            glideSpeed = new SliderRow(10, 150, 5, v => L.F("{0:0}%", v), changed);
            c.Slider(L.T("Glide speed"), glideSpeed, L.T("How fast a glide starts, compared with how fast the page was moving when you let go."));
            liveGlide = SettingsForm.Hint("", m.SectionWidth - 30);
            liveGlide.ForeColor = SystemColors.ControlText;
            c.Full(liveGlide);
            flow.Controls.Add(c.Box);
        }

        // The Knob tab's "Knob input" line, from the (possibly not yet applied) settings.
        public void ShowKnobInput(Settings s)
        {
            if (knobInput != null) knobInput.Text = KnobInputs.Describe(s);
        }

        public void Load(Profile p)
        {
            on.Checked = p.Enabled;
            lines.Set(p.LinesPerClick);
            smoothOn.Checked = p.Smooth;
            smooth.Set(p.SmoothMs);
            reverse.Checked = p.Reverse;
            start.Set(p.AccelStart);
            full.Set(p.AccelFull);
            top.Set(p.AccelMax);
            glideOn.Checked = p.GlideEnabled;
            need.Set(p.GlideStart);
            clicks.Set(p.GlideMinClicks);
            longest.Set(p.GlideMaxMs);
            glideShort.Set(p.GlideMs / 1000.0);
            glideLong.Set(p.GlideLongMs / 1000.0);
            glideFast.Set(p.GlideFastSpeed);
            glideSpeed.Set(p.GlideStrength);
        }

        public void Read(Profile p)
        {
            p.Enabled = on.Checked;
            p.LinesPerClick = lines.Get();
            p.Smooth = smoothOn.Checked;
            p.SmoothMs = (int)Math.Round(smooth.Get());
            p.Reverse = reverse.Checked;
            p.AccelStart = start.Get();
            p.AccelFull = Math.Max(full.Get(), p.AccelStart + 1);
            p.AccelMax = top.Get();
            p.GlideEnabled = glideOn.Checked;
            p.GlideStart = need.Get();
            p.GlideMinClicks = (int)Math.Round(clicks.Get());
            p.GlideMaxMs = (int)Math.Round(longest.Get());
            p.GlideMs = (int)Math.Round(glideShort.Get() * 1000);
            p.GlideLongMs = Math.Max(p.GlideMs, (int)Math.Round(glideLong.Get() * 1000));
            p.GlideFastSpeed = Math.Max(glideFast.Get(), p.GlideStart + 1);
            p.GlideStrength = (int)Math.Round(glideSpeed.Get());
        }

        // Grey out what does not apply.
        public void UpdateState(Profile p)
        {
            bool en = p.Enabled;
            lines.Enabled = smoothOn.Enabled = en;
            smooth.Enabled = en && p.Smooth;
            reverse.Enabled = top.Enabled = glideOn.Enabled = en;
            start.Enabled = full.Enabled = en && p.AccelMax > 1;
            need.Enabled = clicks.Enabled = longest.Enabled = glideShort.Enabled = glideLong.Enabled = glideSpeed.Enabled = en && p.GlideEnabled;
            glideFast.Enabled = en && p.GlideEnabled && p.GlideLongMs > p.GlideMs;
            curve.Profile = p;
            curve.Enabled = en;
            curve.Invalidate();
        }

        public void RefreshLive(ScrollEngine e, Settings s)
        {
            Profile p = s.For(knob);
            DeviceStats st = e.StatsFor(knob);
            double age = e.NowMs - st.AtMs;

            if (detect != null)
            {
                if (KnobInputs.Describe(s) == L.T("Not recorded yet"))
                {
                    detect.ForeColor = SystemColors.GrayText;
                    detect.Text = L.T("Click Record… and turn the knob, so SilkyScroll can tell it apart from the mouse.");
                    goto knobDone;
                }
                double seen = e.NowMs - e.KnobSeenMs;
                if (seen < 1e8)
                {
                    detect.ForeColor = Color.FromArgb(0, 128, 60);
                    detect.Text = L.F("✓ Knob recognized — last seen {0}.", Ago(seen));
                }
                else
                {
                    detect.ForeColor = SystemColors.GrayText;
                    detect.Text = L.T("Knob not seen yet. Turn it once while this window is open.");
                }
            }
            knobDone:

            curve.MarkerSpeed = age < 2500 ? st.Speed : -1;
            curve.Invalidate();

            string scroll = age < 6000
                ? L.F("Last scroll: {0:0} clicks/s → boost ×{1:0.0} → {2:0.#} lines per click", st.Speed, st.Multiplier, st.Lines)
                  + (st.Classic ? L.F(" (whole notches for {0})", st.Target) : "")
                : L.T(knob ? "Turn the knob to see your speed on the curve." : "Scroll with the mouse to see your speed on the curve.");
            if (liveScroll.Text != scroll) liveScroll.Text = scroll;

            string glide;
            if (!p.Enabled) glide = L.T(knob ? "SilkyScroll leaves the knob alone: its clicks pass through unchanged." : "SilkyScroll leaves the mouse wheel alone: its notches pass through unchanged.");
            else if (st.Braked && age < 2500) glide = L.T("Glide stopped.");
            else if (e.Gliding && e.GlidingKnob == knob && st.GlideAtMs >= st.AtMs)
                glide = L.F("Gliding… {3:0.0} s, about {0:0} lines (flick: {1:0} clicks/s, {2} clicks).", st.GlideLines, st.Peak, st.RunClicks, st.GlideMs / 1000);
            else if (age < 6000 && st.GlideAtMs >= st.AtMs)
                glide = L.F("Last flick: {0:0} clicks/s, {1} clicks → glided {3:0.0} s, about {2:0} lines.", st.Peak, st.RunClicks, st.GlideLines, st.GlideMs / 1000);
            else if (age < 6000 && p.GlideEnabled && st.RunClicks >= 2)
            {
                string why = st.RunMs > p.GlideMaxMs ? L.F("continuous scrolling ({0:0} ms), so boost only, no glide", st.RunMs)
                    : st.Peak < p.GlideStart ? L.F("too slow to glide (needs {0:0})", p.GlideStart)
                    : st.RunClicks < p.GlideMinClicks ? L.F("too few clicks to glide (needs {0})", p.GlideMinClicks)
                    : L.T("no glide");
                glide = L.F("Last scroll: {0:0} clicks/s, {1} clicks → {2}.", st.Peak, st.RunClicks, why);
            }
            else glide = p.GlideEnabled ? L.T(knob ? "Spin fast and let go to see a glide." : "Flick fast and let go to see a glide.") : L.T("Glide is off.");
            if (liveGlide.Text != glide) liveGlide.Text = glide;
        }

        internal static string Ago(double ms)
        {
            if (ms < 1500) return L.T("just now");
            if (ms < 60000) return L.F("{0:0} s ago", ms / 1000);
            if (ms < 3600000) return L.F("{0:0} min ago", ms / 60000);
            return L.T("over an hour ago");
        }
    }

    // Sizes derived from the font, so the layout scales with the display's DPI.
    internal sealed class Metrics
    {
        public readonly int Em, SectionWidth, LabelWidth, ValueWidth, RowHeight;
        public readonly ToolTip Tips = Info.NewToolTip();
        public Metrics(Font f)
        {
            Em = f.Height;
            SectionWidth = Em * 31;
            LabelWidth = Em * 8;
            ValueWidth = Em * 6;
            RowHeight = (int)(Em * 1.8);
        }
        public Section NewSection(string title)
        {
            Section s = new Section(title, SectionWidth, LabelWidth, ValueWidth, RowHeight);
            s.Tips = Tips;
            s.Em = Em;
            return s;
        }
    }

    internal sealed class SettingsForm : System.Windows.Forms.Form
    {
        readonly TrayApp app;
        readonly Metrics m;
        bool loading;

        TabControl tabs;
        DeviceTab mouseTab, knobTab;
        CheckBox chkEnabled, chkShift, chkStartup, chkPauseFullscreen, chkKnobProfile;
        RadioButton rbCloseTray, rbCloseQuit;
        TextBox txtClassic, txtPauseApps;
        ComboBox cboLanguage;
        Label lblStatus, lblPad, lblKnob, lblInstall;
        Button btnInstall, btnUninstall, btnOpenPlace, btnReset;
        ListView lvPlaces;
        ToolTip copyTip; // the short "Copied" note after a click on a path
        InfoIcon installInfo;
        ProfilesTab profilesTab;
        Button btnApply, btnDiscard;
        Label lblPending;

        // Edits wait for Apply. Until then they are previewed only while this window is in front (so "Try it here"
        // shows them); everywhere else the applied settings stay in use.
        Settings pending;
        bool previewing;
        string discardedNote = "";
        TestPad pad;
        Timer uiTimer;
        CalibrationForm calForm;

        static readonly string[] LanguageCodes = { "auto", "en", "zh" };

        public SettingsForm(TrayApp app)
        {
            this.app = app;
            Text = L.T("SilkyScroll – smooth scrolling");
            Font = L.UiFont();
            AutoScaleMode = AutoScaleMode.None; // sizes below are computed from the font
            m = new Metrics(Font);
            Icon = IconArt.MakeIcon(32, true);
            StartPosition = FormStartPosition.CenterScreen;
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(m.Em * 62, work.Width - 40), Math.Min(m.Em * 57, work.Height - 60));
            MinimumSize = new Size(m.Em * 50, m.Em * 30);
            BuildUi();
            LoadFromSettings(app.Engine.Settings);
            uiTimer = new Timer();
            uiTimer.Interval = 100;
            uiTimer.Tick += delegate { RefreshLive(); };
            uiTimer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            uiTimer.Stop();
            if (calForm != null && !calForm.IsDisposed) calForm.Close();
            app.SaveNow();
            base.OnFormClosed(e);
        }

        // Used by --render-ui: show off-screen without taking focus from whatever is in front.
        public bool NoActivate;
        protected override bool ShowWithoutActivation { get { return NoActivate; } }

        public void SelectTab(int i) { if (i >= 0 && i < tabs.TabCount) tabs.SelectedIndex = i; RefreshLive(); }
        public int TabCount { get { return tabs.TabCount; } }
        public int CurrentTab { get { return tabs.SelectedIndex; } }

        // ---------- small builders shared with DeviceTab ----------

        internal static FlowLayoutPanel Flow()
        {
            FlowLayoutPanel f = new FlowLayoutPanel();
            f.FlowDirection = FlowDirection.TopDown;
            f.WrapContents = false;
            f.AutoScroll = true;
            f.Dock = DockStyle.Fill;
            f.Padding = new Padding(10, 10, 6, 6);
            return f;
        }

        internal static CheckBox Check(string text, EventHandler changed)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            c.Margin = new Padding(2, 4, 2, 4);
            if (changed != null) c.CheckedChanged += changed;
            return c;
        }

        internal static Label Hint(string text, int maxWidth)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = SystemColors.GrayText;
            l.MaximumSize = new Size(maxWidth, 0);
            l.Margin = new Padding(3, 4, 3, 4);
            return l;
        }

        // ---------- UI ----------

        void BuildUi()
        {
            EventHandler changed = Changed;

            mouseTab = new DeviceTab(false, m, changed, OpenCalibration);
            knobTab = new DeviceTab(true, m, changed, OpenCalibration, app.Hooks != null ? (Action)RecordKnob : null);

            // General tab
            TabPage general = new TabPage(L.T("General"));
            general.UseVisualStyleBackColor = false;
            general.BackColor = SystemColors.Window;
            FlowLayoutPanel gflow = Flow();
            general.Controls.Add(gflow);
            chkEnabled = Check(L.T("SilkyScroll is on"), changed);
            chkEnabled.Font = new Font(Font, FontStyle.Bold);
            chkEnabled.Margin = new Padding(2, 2, 2, 8);
            gflow.Controls.Add(chkEnabled);

            // Knob: off by default; then nothing about a knob appears anywhere.
            Section devices = m.NewSection(L.T("Knob"));
            chkKnobProfile = Check(L.T("I use a scroll knob"), changed);
            devices.FullInfo(chkKnobProfile, L.T("For a knob or dial, for example on a macro keypad. On: a Knob tab appears, where you record what the knob sends and give it its own settings. Off: every scroll wheel uses the Mouse settings, and nothing about a knob is shown."));
            gflow.Controls.Add(devices.Box);

            // Startup and closing: nothing runs at startup unless chosen; closing can quit.
            Section run = m.NewSection(L.T("Startup and closing"));
            chkStartup = Check(L.T("Start with Windows"), changed);
            run.FullInfo(chkStartup, L.T("Starts in the tray, without opening this window. Off unless you turn it on."));
            Label whenClose = new Label();
            whenClose.Text = L.T("When I close this window:");
            whenClose.AutoSize = true;
            whenClose.Margin = new Padding(3, 8, 3, 2);
            run.Full(whenClose);
            // The two choices sit in different rows, so they are kept exclusive by hand.
            rbCloseTray = new RadioButton();
            rbCloseTray.Text = L.T("Keep running in the tray");
            rbCloseTray.AutoSize = true;
            rbCloseTray.CheckedChanged += delegate { if (rbCloseTray.Checked) rbCloseQuit.Checked = false; };
            rbCloseTray.CheckedChanged += changed;
            run.FullInfo(rbCloseTray, L.T("Scrolling stays smooth after you close this window. Quit any time from the tray icon menu."));
            rbCloseQuit = new RadioButton();
            rbCloseQuit.Text = L.T("Quit SilkyScroll");
            rbCloseQuit.AutoSize = true;
            rbCloseQuit.CheckedChanged += delegate { if (rbCloseQuit.Checked) rbCloseTray.Checked = false; };
            rbCloseQuit.CheckedChanged += changed;
            run.FullInfo(rbCloseQuit, L.T("SilkyScroll only changes scrolling while it runs. With this choice, scrolling goes back to normal when you close the window, until you start SilkyScroll again."));
            gflow.Controls.Add(run.Box);

            Section lang = m.NewSection(L.T("Language"));
            cboLanguage = new ComboBox();
            cboLanguage.DropDownStyle = ComboBoxStyle.DropDownList;
            cboLanguage.Items.Add(L.T("Same as Windows"));
            cboLanguage.Items.Add("English");
            cboLanguage.Items.Add("中文");
            cboLanguage.SelectedIndexChanged += changed;
            lang.Row(L.T("Language"), cboLanguage);
            gflow.Controls.Add(lang.Box);

            Section gaming = m.NewSection(L.T("While gaming"));
            chkPauseFullscreen = Check(L.T("Pause during full-screen games"), changed);
            gaming.FullInfo(chkPauseFullscreen, L.T("While a game or another full-screen app is in front, SilkyScroll removes all its hooks, so games get your mouse untouched. It resumes when you switch away."));
            txtPauseApps = new TextBox();
            txtPauseApps.TextChanged += changed;
            Info.Cue(txtPauseApps, L.T("e.g. valorant, cs2"));
            gaming.Row(L.T("Also pause for"), txtPauseApps, L.T("Program names, comma separated (for example: valorant, cs2). While paused, SilkyScroll removes all its hooks, so games get your mouse and keyboard untouched. It resumes when you switch away."));
            gflow.Controls.Add(gaming.Box);

            Section other = m.NewSection(L.T("Other"));
            chkShift = Check(L.T("Hold Shift to scroll sideways"), changed);
            other.Full(chkShift);
            txtClassic = new TextBox();
            txtClassic.TextChanged += changed;
            Info.Cue(txtClassic, L.T("e.g. notepad, mmc"));
            other.Row(L.T("Whole-notch apps"), txtClassic, L.T("For older apps that jump too far with smooth steps: they get whole notches instead. Program names, comma separated (for example: notepad, mmc)."));
            gflow.Controls.Add(other.Box);

            // Installation and files: everything SilkyScroll puts on this PC, with install / uninstall.
            Section inst = m.NewSection(L.T("Installation and files"));
            lblInstall = new Label();
            lblInstall.AutoSize = true;
            lblInstall.Margin = new Padding(3, 4, 0, 2);
            installInfo = new InfoIcon("", m.Tips, m.Em);
            FlowLayoutPanel instHead = new FlowLayoutPanel();
            instHead.AutoSize = true;
            instHead.WrapContents = false;
            instHead.Margin = new Padding(0);
            instHead.Controls.Add(lblInstall);
            instHead.Controls.Add(installInfo);
            inst.Full(instHead);
            lvPlaces = new ListView();
            lvPlaces.View = View.Details;
            lvPlaces.FullRowSelect = true;
            lvPlaces.MultiSelect = false;
            lvPlaces.HideSelection = false;
            lvPlaces.ShowItemToolTips = true;
            lvPlaces.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            lvPlaces.Columns.Add(L.T("What"), m.Em * 11);
            lvPlaces.Columns.Add(L.T("Where"), m.Em * 40);
            lvPlaces.Width = m.SectionWidth - 30;
            lvPlaces.Height = m.Em * 9;
            lvPlaces.Margin = new Padding(3, 2, 3, 4);
            lvPlaces.SelectedIndexChanged += delegate { btnOpenPlace.Enabled = PlacePath() != ""; };
            lvPlaces.DoubleClick += delegate { OpenPlace(); };
            // A click copies the row's path; so does Ctrl+C.
            copyTip = new ToolTip();
            copyTip.ShowAlways = true;
            // MouseDown, not MouseClick: the list reports its clicks from where the pointer is when Windows gets
            // round to it, which can be a different row.
            lvPlaces.MouseDown += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || e.Clicks > 1) return;
                ListViewItem it = lvPlaces.GetItemAt(e.X, e.Y);
                if (it != null) CopyPlace(it, new Point(e.X + m.Em / 2, e.Y + m.Em));
            };
            lvPlaces.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (!e.Control || e.KeyCode != Keys.C || lvPlaces.SelectedItems.Count == 0) return;
                ListViewItem it = lvPlaces.SelectedItems[0];
                CopyPlace(it, new Point(it.Bounds.Left + m.Em, it.Bounds.Bottom + 2));
                e.Handled = e.SuppressKeyPress = true;
            };
            inst.Full(lvPlaces);
            FlowLayoutPanel instButtons = new FlowLayoutPanel();
            instButtons.AutoSize = true;
            instButtons.WrapContents = false;
            instButtons.Margin = new Padding(0, 2, 0, 2);
            btnOpenPlace = new Button();
            btnOpenPlace.AutoSize = true;
            btnOpenPlace.Text = L.T("Show in Explorer");
            btnOpenPlace.Enabled = false;
            btnOpenPlace.Click += delegate { OpenPlace(); };
            btnInstall = new Button();
            btnInstall.AutoSize = true;
            btnInstall.Click += delegate { InstallClicked(); };
            btnUninstall = new Button();
            btnUninstall.AutoSize = true;
            btnUninstall.Text = L.T("Uninstall…");
            btnUninstall.Click += delegate { UninstallClicked(); };
            instButtons.Controls.Add(btnOpenPlace);
            instButtons.Controls.Add(btnInstall);
            instButtons.Controls.Add(btnUninstall);
            inst.Full(instButtons);
            if (!Program.DocsMode) gflow.Controls.Add(inst.Box); // pictures for the docs leave out personal paths

            lblStatus = Hint("", m.SectionWidth);
            lblStatus.ForeColor = SystemColors.ControlText;
            gflow.Controls.Add(lblStatus);

            profilesTab = new ProfilesTab(app, m, this, delegate(Settings s) { LoadFromSettings(s); }, EnsureApplied);

            tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.Padding = new Point(14, 4);
            tabs.TabPages.Add(mouseTab.Page);
            tabs.TabPages.Add(knobTab.Page); // removed again by SyncKnobTab when there is no knob profile
            tabs.TabPages.Add(profilesTab.Page);
            tabs.TabPages.Add(general);
            tabs.Margin = new Padding(8, 8, 4, 0);
            tabs.SelectedIndexChanged += delegate { if (btnReset != null) btnReset.Visible = tabs.SelectedTab != profilesTab.Page; };

            // Test area
            pad = new TestPad();
            pad.Dock = DockStyle.Fill;
            lblPad = Hint(L.T("Scroll here to try your settings."), m.Em * 22);
            lblPad.Dock = DockStyle.Bottom;
            GroupBox right = new GroupBox();
            right.Text = L.T("Try it here");
            right.Dock = DockStyle.Fill;
            right.Padding = new Padding(8);
            right.Margin = new Padding(4, 8, 8, 0);
            right.Controls.Add(pad);
            right.Controls.Add(lblPad);

            // Bottom bar
            FlowLayoutPanel bottom = new FlowLayoutPanel();
            bottom.FlowDirection = FlowDirection.RightToLeft;
            bottom.Dock = DockStyle.Fill;
            bottom.AutoSize = true;
            bottom.Padding = new Padding(8, 6, 8, 8);
            Button close = new Button();
            close.Text = L.T("Close");
            close.AutoSize = true;
            close.MinimumSize = new Size(m.Em * 6, 0);
            close.Click += delegate { Close(); };
            Button reset = new Button();
            reset.Text = L.T("Reset this tab");
            reset.AutoSize = true;
            reset.Click += delegate { ResetTab(); };
            btnReset = reset;
            btnApply = new Button();
            btnApply.Text = L.T("Apply");
            btnApply.AutoSize = true;
            btnApply.MinimumSize = new Size(m.Em * 6, 0);
            btnApply.Font = new Font(Font, FontStyle.Bold);
            btnApply.Click += delegate { ApplyChanges(); };
            btnDiscard = new Button();
            btnDiscard.Text = L.T("Discard changes");
            btnDiscard.AutoSize = true;
            btnDiscard.Click += delegate { DiscardChanges(); };
            lblPending = Hint("", m.Em * 16);
            lblPending.Margin = new Padding(3, 8, 12, 3);
            lblPending.Font = new Font(Font, FontStyle.Bold);
            bottom.Controls.Add(close);
            bottom.Controls.Add(btnApply);
            bottom.Controls.Add(btnDiscard);
            bottom.Controls.Add(reset);
            bottom.Controls.Add(lblPending);
            // Knob recognition, visible on every tab.
            lblKnob = Hint("", m.Em * 16);
            lblKnob.Margin = new Padding(3, 8, 12, 3);
            bottom.Controls.Add(lblKnob);
            CancelButton = close;

            TableLayoutPanel main = new TableLayoutPanel();
            main.Dock = DockStyle.Fill;
            main.ColumnCount = 2;
            main.RowCount = 2;
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, m.SectionWidth + m.Em * 3));
            main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            main.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            main.Controls.Add(tabs, 0, 0);
            main.Controls.Add(right, 1, 0);
            main.Controls.Add(bottom, 0, 1);
            main.SetColumnSpan(bottom, 2);
            Controls.Add(main);
        }

        // ---------- settings <-> controls ----------

        // Shows applied settings (at start, and after a change made elsewhere: tray menu, profile, calibration).
        public void LoadFromSettings(Settings s)
        {
            if (pending != null) discardedNote = L.T("Unapplied changes were discarded because the settings were changed from the tray menu or a profile.");
            pending = null;
            StopPreview();
            LoadControls(s);
            UpdatePending();
        }

        void LoadControls(Settings s)
        {
            loading = true;
            try
            {
                mouseTab.Load(s.Mouse);
                knobTab.Load(s.Knob);
                chkEnabled.Checked = s.Enabled;
                chkShift.Checked = s.ShiftHorizontal;
                txtClassic.Text = s.ClassicApps;
                chkPauseFullscreen.Checked = s.PauseInFullscreen;
                txtPauseApps.Text = s.PauseApps;
                cboLanguage.SelectedIndex = Math.Max(0, Array.IndexOf(LanguageCodes, s.Language));
                bool startup = false;
                try { startup = Startup.IsEnabled(); } catch { }
                chkStartup.Checked = startup;
                chkKnobProfile.Checked = s.KnobProfile;
                knobTab.ShowKnobInput(s);
                rbCloseTray.Checked = s.CloseToTray;
                rbCloseQuit.Checked = !s.CloseToTray;
                SyncKnobTab(s.KnobProfile);
                UpdateInstall();
                profilesTab.Show(s);
            }
            finally { loading = false; }
            UpdateState(s);
            UpdateTitle(s);
        }

        // The Knob tab only exists with a separate knob profile.
        void SyncKnobTab(bool on)
        {
            bool has = tabs.TabPages.Contains(knobTab.Page);
            if (on && !has) tabs.TabPages.Insert(1, knobTab.Page);
            else if (!on && has) tabs.TabPages.Remove(knobTab.Page);
        }

        public void SelectProfilesTab() { tabs.SelectedTab = profilesTab.Page; }

        // The window title shows the active profile, and whether the settings changed since it was loaded or saved.
        void UpdateTitle(Settings s)
        {
            string t = L.T("SilkyScroll – smooth scrolling");
            if (s.ActiveProfile.Length > 0 && Profiles.Exists(s.ActiveProfile))
                t += " — " + (Profiles.Matches(s.ActiveProfile, s) ? L.F("profile: {0}", s.ActiveProfile) : L.F("profile: {0} (changed)", s.ActiveProfile));
            if (Text != t) Text = t;
        }

        // ---------- installation ----------

        void UpdateInstall()
        {
            bool installed = Installer.IsInstalled, here = Installer.RunningInstalled;
            if (here)
            {
                lblInstall.Text = L.T("Installed for this Windows user");
                installInfo.Tip = L.T("Installed for this Windows user. To uninstall, click Uninstall… below, or use Windows Settings → Apps → SilkyScroll.");
            }
            else if (installed)
            {
                lblInstall.Text = L.T("This copy is not the installed one");
                installInfo.Tip = L.F("An installed copy exists, but this window belongs to a copy running from {0}. Click \"Install again\" to replace the installed copy with this one.", System.IO.Path.GetDirectoryName(Application.ExecutablePath));
            }
            else
            {
                lblInstall.Text = L.T("Not installed");
                installInfo.Tip = L.T("Not installed: SilkyScroll runs from where you started it. Installing adds it to the Start menu and to Windows Settings → Apps, without administrator rights.");
            }
            btnInstall.Text = installed ? L.T("Install again") : L.T("Install…");
            btnInstall.Visible = !here;
            btnUninstall.Visible = installed;

            lvPlaces.BeginUpdate();
            lvPlaces.Items.Clear();
            foreach (string[] row in Installer.Locations())
            {
                ListViewItem it = new ListViewItem(row[0]);
                it.SubItems.Add(row[1]);
                it.Tag = row;
                string hint = CopyText(row) == "" ? "" : row[2] != "" ? L.T("Click to copy. Double-click to open.") : L.T("Click to copy.");
                it.ToolTipText = hint == "" ? row[1] : row[1] + "\r\n" + hint;
                if (row[2] == "") it.ForeColor = SystemColors.GrayText;
                lvPlaces.Items.Add(it);
            }
            lvPlaces.EndUpdate();
            btnOpenPlace.Enabled = false;
        }

        string PlacePath() { return lvPlaces.SelectedItems.Count > 0 ? ((string[])lvPlaces.SelectedItems[0].Tag)[2] : ""; }

        // What a click on a row copies: its path or registry key, or "" for a row that only says "none" or "off".
        static string CopyText(string[] row)
        {
            string where = row[1];
            if (where.IndexOf('\\') < 0) return "";
            int arrow = where.IndexOf(" \u2192 "); // "...\Run → SilkyScroll": the key, without the value name
            return arrow > 0 ? where.Substring(0, arrow) : where;
        }

        void CopyPlace(ListViewItem it, Point at)
        {
            string text = CopyText((string[])it.Tag);
            if (text == "") return;
            string note;
            try { Clipboard.SetDataObject(text, true, 5, 100); note = "\u2713 " + L.T("Copied"); }
            catch (Exception ex) { note = L.T("Could not copy: ") + ex.Message; }
            copyTip.Show(note, lvPlaces, at, 1500);
        }

        void OpenPlace()
        {
            string p = PlacePath();
            try
            {
                if (System.IO.File.Exists(p)) System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + p + "\"");
                else if (System.IO.Directory.Exists(p)) System.Diagnostics.Process.Start("explorer.exe", "\"" + p + "\"");
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        }

        void InstallClicked()
        {
            if (!EnsureApplied()) return;
            bool startup;
            using (InstallDialog d = new InstallDialog(true))
            {
                if (d.ShowDialog(this) != DialogResult.Yes) return;
                startup = d.StartWithWindows;
            }
            try { Installer.Install(startup); }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("Could not install SilkyScroll: ") + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            // Hand over to the installed copy: it closes this one and opens its own settings window.
            app.SaveNow();
            try { Installer.StartInstalled("--takeover"); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); UpdateInstall(); }
        }

        void UninstallClicked()
        {
            if (!EnsureApplied()) return;
            bool deleteSettings;
            using (UninstallDialog d = new UninstallDialog())
            {
                d.StartPosition = FormStartPosition.CenterParent;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                deleteSettings = d.DeleteSettings;
            }
            bool here = Installer.RunningInstalled;
            app.SaveNow();
            app.SkipSave = deleteSettings; // don't write the settings again after they were deleted
            try { Installer.Uninstall(deleteSettings); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
            if (here)
            {
                MessageBox.Show(this, L.T("SilkyScroll was uninstalled and will close now."), Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                app.Exit();
                return;
            }
            app.SkipSave = false;
            LoadFromSettings(app.SavedSettings);
        }

        Settings ReadFromUi()
        {
            // Starts from the edits not applied yet, so a recorded knob input (not a control) is kept.
            Settings s = (pending ?? app.SavedSettings).Clone();
            mouseTab.Read(s.Mouse);
            knobTab.Read(s.Knob);
            s.Enabled = chkEnabled.Checked;
            s.ShiftHorizontal = chkShift.Checked;
            s.ClassicApps = txtClassic.Text;
            s.PauseInFullscreen = chkPauseFullscreen.Checked;
            s.PauseApps = txtPauseApps.Text;
            s.Language = LanguageCodes[Math.Max(0, cboLanguage.SelectedIndex)];
            s.KnobProfile = chkKnobProfile.Checked;
            s.CloseToTray = !rbCloseQuit.Checked;
            s.Sanitize();
            return s;
        }

        void Changed(object sender, EventArgs e)
        {
            if (loading) return;
            if (sender is RadioButton && !((RadioButton)sender).Checked) return; // the other button of the pair reports too
            Settings s = ReadFromUi();
            if (sender == chkKnobProfile) SyncKnobTab(s.KnobProfile);
            SetPending(s);
        }

        static bool StartupOn()
        {
            try { return Startup.IsEnabled(); } catch { return false; }
        }

        // Edited settings become pending when they differ from the applied ones.
        void SetPending(Settings s)
        {
            discardedNote = "";
            bool differs = s.ToText() != app.SavedSettings.ToText() || chkStartup.Checked != StartupOn();
            pending = differs ? s : null;
            UpdateState(s);
            UpdateTitle(s);
            profilesTab.ShowStatus(s);
            UpdatePending();
            if (pending != null && Form.ActiveForm == this) { app.Preview(pending); previewing = true; }
            else if (pending == null) StopPreview();
        }

        void StopPreview()
        {
            if (!previewing) return;
            previewing = false;
            app.EndPreview();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (pending != null && !previewing) { app.Preview(pending); previewing = true; }
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            StopPreview(); // other windows keep the applied settings
        }

        void UpdatePending()
        {
            bool p = pending != null;
            btnApply.Enabled = btnDiscard.Enabled = p;
            AcceptButton = p ? btnApply : null;
            string text = p ? "● " + L.T("Not applied") : discardedNote.Length > 0 ? "● " + L.T("Changes discarded") : "";
            string tip = p ? L.T("Not applied yet: try your changes here, then click Apply to use them everywhere.") : discardedNote;
            if (lblPending.Text != text) lblPending.Text = text;
            Info.Set(m.Tips, tip.Length > 0 ? tip : " ", lblPending);
            lblPending.ForeColor = Color.FromArgb(190, 90, 0);
        }

        public bool HasPending { get { return pending != null; } }

        public void ApplyChanges()
        {
            if (pending == null) return;
            Settings s = pending;
            bool langChanged = s.Language != app.SavedSettings.Language;
            if (chkStartup.Checked != StartupOn())
            {
                try { Startup.Set(chkStartup.Checked); }
                catch (Exception ex) { MessageBox.Show(this, L.T("Could not change the startup setting: ") + ex.Message, Text); }
            }
            pending = null;
            previewing = false;
            app.Apply(s); // ends the preview, applies everywhere and saves
            UpdatePending();
            UpdateInstall();
            UpdateTitle(s);
            profilesTab.ShowStatus(s);
            if (langChanged)
            {
                L.Use(s.Language);
                app.ReopenSettings(this); // rebuild the window in the new language
            }
        }

        void DiscardChanges()
        {
            pending = null;
            StopPreview();
            LoadControls(app.SavedSettings);
            UpdatePending();
        }

        // Before an action that works on the applied settings (profiles, calibration): apply or discard first.
        bool EnsureApplied()
        {
            if (pending == null) return true;
            using (PendingChangesDialog d = new PendingChangesDialog(L.T("Apply your changes first?")))
            {
                DialogResult r = d.ShowDialog(this);
                if (r == DialogResult.Yes) ApplyChanges();
                else if (r == DialogResult.No) DiscardChanges();
                return r != DialogResult.Cancel;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (pending != null && e.CloseReason != CloseReason.WindowsShutDown && e.CloseReason != CloseReason.TaskManagerClosing)
            {
                using (PendingChangesDialog d = new PendingChangesDialog(L.T("Apply your changes before closing?")))
                {
                    DialogResult r = d.ShowDialog(this);
                    if (r == DialogResult.Cancel) { e.Cancel = true; return; }
                    if (r == DialogResult.Yes) ApplyChanges();
                    else DiscardChanges();
                }
            }
            StopPreview();
            base.OnFormClosing(e);
        }

        void UpdateState(Settings s)
        {
            mouseTab.UpdateState(s.Mouse);
            knobTab.UpdateState(s.Knob);
        }

        // Record what the knob sends; the result is an edit like any other (it waits for Apply).
        void RecordKnob()
        {
            if (app.Hooks == null) return;
            using (KnobRecordDialog d = new KnobRecordDialog(app.Hooks))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                Settings s = ReadFromUi();
                s.KnobInput = d.ResultInput;
                s.KnobDevice = d.ResultDevice;
                s.KnobFlip = d.ResultFlip;
                s.KnobUpKey = d.ResultUp;
                s.KnobDownKey = d.ResultDown;
                s.Sanitize();
                knobTab.ShowKnobInput(s);
                SetPending(s);
            }
        }

        void OpenCalibration(bool knob)
        {
            if (calForm != null && !calForm.IsDisposed) { calForm.Activate(); return; }
            if (!EnsureApplied()) return;
            Action<bool> other = null;
            if (app.SavedSettings.KnobProfile) other = delegate(bool otherDevice) { BeginInvoke((MethodInvoker)delegate { OpenCalibration(otherDevice); }); };
            calForm = new CalibrationForm(app, knob, delegate(Settings s) { LoadFromSettings(s); }, other);
            calForm.FormClosed += delegate { calForm = null; };
            calForm.Show(this);
        }

        void ResetTab()
        {
            string which = tabs.SelectedTab == null ? "" : tabs.SelectedTab.Text;
            if (MessageBox.Show(this, L.F("Reset the {0} tab to its defaults?", which), Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Settings s = (pending ?? app.SavedSettings).Clone();
            if (tabs.SelectedTab == mouseTab.Page) s.Mouse = Profile.MouseDefaults();
            else if (tabs.SelectedTab == knobTab.Page) s.Knob = Profile.KnobDefaults();
            else
            {
                Settings d = new Settings();
                s.Enabled = d.Enabled; s.ShiftHorizontal = d.ShiftHorizontal; s.ClassicApps = d.ClassicApps;
                s.PauseInFullscreen = d.PauseInFullscreen; s.PauseApps = d.PauseApps; s.CloseToTray = d.CloseToTray;
            }
            LoadControls(s);
            SetPending(s);
        }

        void RefreshLive()
        {
            ScrollEngine e = app.Engine;
            Settings s = e.Settings;
            if (tabs.SelectedTab == mouseTab.Page) mouseTab.RefreshLive(e, s);
            else if (tabs.SelectedTab == knobTab.Page) knobTab.RefreshLive(e, s);

            // Only say something when it is not simply running.
            string status = app.StatusText();
            if (status == L.T("Running. Closing this window keeps SilkyScroll in the tray.")) status = "";
            if (lblStatus.Text != status) lblStatus.Text = status;

            double seen = e.NowMs - e.KnobSeenMs;
            string knobText = !s.KnobProfile ? "" : seen < 1e8 ? "● " + L.T("Knob recognized") : "○ " + L.T("Knob not seen yet");
            if (lblKnob.Text != knobText)
            {
                lblKnob.Text = knobText;
                lblKnob.ForeColor = seen < 1e8 ? Color.FromArgb(0, 128, 60) : SystemColors.GrayText;
                Info.Set(m.Tips, seen < 1e8 ? L.F("✓ Knob recognized — last seen {0}.", DeviceTab.Ago(seen))
                                            : L.T("Knob not seen yet. Turn it once while this window is open."), lblKnob);
            }
        }
    }
}
