using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace SilkyScroll
{
    // Explanations live in tooltips instead of paragraphs: a small (i) icon next to an option, and a tooltip on
    // every setting's label. The window stays short; the details are one hover (or click) away.
    internal static class Info
    {
        public static ToolTip NewToolTip()
        {
            ToolTip t = new ToolTip();
            t.AutoPopDelay = 30000;
            t.InitialDelay = 250;
            t.ReshowDelay = 100;
            t.ShowAlways = true;
            return t;
        }

        // Tooltips don't wrap on their own: break lines at about `width` columns (CJK characters count double).
        public static string Wrap(string text, int width = 60)
        {
            StringBuilder outp = new StringBuilder();
            bool first = true;
            foreach (string para in text.Split('\n'))
            {
                if (!first) outp.Append('\n');
                first = false;
                StringBuilder line = new StringBuilder();
                int col = 0, lastSpace = -1;
                foreach (char ch in para)
                {
                    line.Append(ch);
                    col += Cols(ch);
                    if (ch == ' ') lastSpace = line.Length - 1;
                    if (col <= width) continue;
                    // Too long: break at the last space (Latin text), or before this character (CJK, long words).
                    string head, rest;
                    if (lastSpace > 0 && ch < 0x2E80)
                    {
                        head = line.ToString(0, lastSpace);
                        rest = line.ToString(lastSpace + 1, line.Length - lastSpace - 1);
                    }
                    else
                    {
                        head = line.ToString(0, line.Length - 1);
                        rest = ch.ToString();
                    }
                    outp.Append(head.TrimEnd()).Append('\n');
                    line.Length = 0;
                    line.Append(rest);
                    col = 0;
                    foreach (char c in rest) col += Cols(c);
                    lastSpace = rest.LastIndexOf(' ');
                }
                outp.Append(line.ToString());
            }
            return outp.ToString();
        }

        static int Cols(char c) { return c >= 0x2E80 ? 2 : 1; }

        public static void Set(ToolTip tips, string tip, params Control[] controls)
        {
            if (tips == null || string.IsNullOrEmpty(tip)) return;
            string w = Wrap(tip);
            foreach (Control c in controls) if (c != null) tips.SetToolTip(c, w);
        }

        // A control followed by an (i) icon, on one line.
        public static Control With(Control c, string tip, ToolTip tips, int em)
        {
            FlowLayoutPanel p = new FlowLayoutPanel();
            p.AutoSize = true;
            p.WrapContents = false;
            p.Margin = new Padding(0);
            p.Padding = new Padding(0);
            p.Controls.Add(c);
            InfoIcon icon = new InfoIcon(tip, tips, em);
            p.Controls.Add(icon);
            Set(tips, tip, c);
            return p;
        }

        // Grey example text inside an empty text box.
        public static void Cue(TextBox box, string text)
        {
            EventHandler set = delegate { SendMessage(box.Handle, 0x1501 /* EM_SETCUEBANNER */, new IntPtr(1), text); };
            if (box.IsHandleCreated) set(box, EventArgs.Empty);
            else box.HandleCreated += set;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    }

    // A small round (i). Hover shows the explanation; a click shows it too (and keeps it up a while).
    internal sealed class InfoIcon : Control
    {
        string tip;
        readonly ToolTip tips;
        bool hover;

        public string Tip
        {
            set { tip = Info.Wrap(value); if (tips != null) tips.SetToolTip(this, tip); AccessibleName = value; }
        }

        public InfoIcon(string tip, ToolTip tips, int em)
        {
            this.tip = Info.Wrap(tip);
            this.tips = tips;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            int s = Math.Max(14, (int)(em * 0.85));
            Size = new Size(s, s);
            Margin = new Padding(2, Math.Max(2, (em + 8 - s) / 2), 2, 0);
            Cursor = Cursors.Help;
            TabStop = false;
            AccessibleName = tip;
            AccessibleRole = AccessibleRole.HelpBalloon;
            if (tips != null) tips.SetToolTip(this, this.tip);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            if (tips != null) tips.Show(tip, this, 0, Height + 2, 20000);
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color c = hover ? Color.FromArgb(40, 100, 220) : Color.FromArgb(120, 130, 150);
            RectangleF r = new RectangleF(0.75f, 0.75f, Width - 2.5f, Height - 2.5f);
            if (hover) using (SolidBrush fill = new SolidBrush(c)) g.FillEllipse(fill, r);
            else using (Pen pen = new Pen(c, 1.3f)) g.DrawEllipse(pen, r);
            Color ic = hover ? Color.White : c;
            float w = Width;
            using (SolidBrush b = new SolidBrush(ic))
            {
                float d = Math.Max(1.6f, w * 0.13f);
                g.FillEllipse(b, w / 2 - d / 2 - 0.5f, w * 0.22f, d, d);           // the dot
                g.FillRectangle(b, w / 2 - d / 2 - 0.5f, w * 0.42f, d, w * 0.33f); // the stem
            }
        }
    }
}
