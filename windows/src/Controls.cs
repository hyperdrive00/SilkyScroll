using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace SilkyScroll
{
    internal static class IconArt
    {
        // A knob with an indicator line and an orange arc. Gray when scrolling is turned off.
        public static Bitmap Draw(int size, bool enabled)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                float s = size;
                RectangleF knob = new RectangleF(s * 0.17f, s * 0.17f, s * 0.66f, s * 0.66f);
                Color a = enabled ? Color.FromArgb(96, 128, 255) : Color.FromArgb(150, 150, 150);
                Color b = enabled ? Color.FromArgb(36, 56, 160) : Color.FromArgb(90, 90, 90);
                using (LinearGradientBrush br = new LinearGradientBrush(knob, a, b, 60f)) g.FillEllipse(br, knob);
                using (Pen pen = new Pen(Color.White, Math.Max(1.6f, s * 0.09f)))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, s * 0.5f, s * 0.27f, s * 0.5f, s * 0.46f);
                }
                Color arc = enabled ? Color.FromArgb(255, 166, 40) : Color.FromArgb(120, 120, 120);
                using (Pen pen = new Pen(arc, Math.Max(1.6f, s * 0.08f)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, s * 0.05f, s * 0.05f, s * 0.9f, s * 0.9f, -70, 140);
                    g.DrawArc(pen, s * 0.05f, s * 0.05f, s * 0.9f, s * 0.9f, 110, 140);
                }
            }
            return bmp;
        }

        public static Icon MakeIcon(int size, bool enabled)
        {
            using (Bitmap bmp = Draw(size, enabled))
            {
                IntPtr h = bmp.GetHicon();
                Icon tmp = Icon.FromHandle(h);
                Icon copy = (Icon)tmp.Clone();
                tmp.Dispose();
                Native.DestroyIcon(h);
                return copy;
            }
        }

        // Writes a .ico file with PNG images (16..256 px), used as the exe icon at build time.
        public static void WriteIco(string path)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 256 };
            byte[][] pngs = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
            {
                using (Bitmap bmp = Draw(sizes[i], true))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    pngs[i] = ms.ToArray();
                }
            }
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(pngs[i].Length); w.Write(offset);
                    offset += pngs[i].Length;
                }
                foreach (byte[] p in pngs) w.Write(p);
            }
        }
    }

    // An endless list to try scrolling in: rows numbered 1 to 100, then 1 to 100 again, in both directions.
    // It scrolls by exact pixels, so it shows how smooth the scrolling is even for fractional wheel steps.
    internal sealed class TestPad : Control
    {
        double offset; // unbounded: scroll up or down forever
        public int WheelEvents;
        public int LastDelta;

        public TestPad()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
            BackColor = SystemColors.Window;
        }

        int RowHeight { get { return Font.Height + 10; } }

        protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            WheelEvents++;
            LastDelta = e.Delta;
            double lines = e.Delta / 120.0 * ScrollEngine.SystemWheelLines();
            offset -= lines * RowHeight;
            Invalidate();
            HandledMouseEventArgs h = e as HandledMouseEventArgs;
            if (h != null) h.Handled = true;
        }

        public void Reset() { offset = 0; WheelEvents = 0; LastDelta = 0; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int rh = RowHeight;
            long first = (long)Math.Floor(offset / rh);
            float y = (float)(first * rh - offset);
            using (SolidBrush alt = new SolidBrush(Color.FromArgb(16, SystemColors.WindowText)))
            using (SolidBrush ten = new SolidBrush(Color.FromArgb(40, 52, 98, 235)))
            using (SolidBrush hundred = new SolidBrush(Color.FromArgb(70, 255, 150, 30)))
            using (SolidBrush text = new SolidBrush(SystemColors.WindowText))
            using (Font bold = new Font(Font, FontStyle.Bold))
            {
                for (long i = first; y < ClientSize.Height; i++, y += rh)
                {
                    int n = (int)(((i % 100) + 100) % 100) + 1; // 1..100, repeating both ways
                    if (n == 100) g.FillRectangle(hundred, 0, y, ClientSize.Width, rh);
                    else if (n % 10 == 0) g.FillRectangle(ten, 0, y, ClientSize.Width, rh);
                    else if ((i & 1) == 1) g.FillRectangle(alt, 0, y, ClientSize.Width, rh);
                    g.DrawString(n.ToString(), n % 10 == 0 ? bold : Font, text, 14, y + 5);
                }
            }
            if (Focused) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }

    // Graph of the acceleration curve: speed multiplier against turning speed, with the last turn marked.
    internal sealed class CurveView : Control
    {
        public Profile Profile;
        public double MarkerSpeed = -1;
        public double MaxSpeed = 60;
        public int TickStep = 10;

        public CurveView()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = SystemColors.Window;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Profile s = Profile;
            if (s == null) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Font small = Font;
            int left = (int)(small.Height * 2.2), bottom = small.Height + 6, top = 8, right = 10;
            Rectangle plot = new Rectangle(left, top, Math.Max(10, Width - left - right), Math.Max(10, Height - top - bottom));
            double yMax = Math.Max(2, Math.Ceiling(s.AccelMax));

            Func<double, float> X = delegate(double v) { return plot.Left + (float)(v / MaxSpeed * plot.Width); };
            Func<double, float> Y = delegate(double m) { return plot.Bottom - (float)((m - 1) / (yMax - 1) * plot.Height); };

            using (Pen grid = new Pen(Color.FromArgb(40, SystemColors.WindowText)))
            using (SolidBrush label = new SolidBrush(SystemColors.GrayText))
            {
                for (int v = 0; v <= MaxSpeed; v += TickStep)
                {
                    g.DrawLine(grid, X(v), plot.Top, X(v), plot.Bottom);
                    string t = v.ToString();
                    SizeF sz = g.MeasureString(t, small);
                    g.DrawString(t, small, label, X(v) - sz.Width / 2, plot.Bottom + 2);
                }
                int stepY = yMax > 10 ? 5 : yMax > 5 ? 2 : 1;
                for (int m = 1; m <= yMax; m += stepY)
                {
                    g.DrawLine(grid, plot.Left, Y(m), plot.Right, Y(m));
                    string t = "×" + m;
                    SizeF sz = g.MeasureString(t, small);
                    g.DrawString(t, small, label, plot.Left - sz.Width - 2, Y(m) - sz.Height / 2);
                }
                string axis = L.T("clicks / second");
                SizeF asz = g.MeasureString(axis, small);
                g.DrawString(axis, small, label, plot.Right - asz.Width, plot.Top);
            }

            using (Pen start = new Pen(Color.FromArgb(120, 255, 140, 0)))
            {
                start.DashStyle = DashStyle.Dash;
                g.DrawLine(start, X(s.AccelStart), plot.Top, X(s.AccelStart), plot.Bottom);
            }

            PointF[] pts = new PointF[121];
            for (int i = 0; i <= 120; i++)
            {
                double v = MaxSpeed * i / 120.0;
                pts[i] = new PointF(X(v), Y(Accel.Multiplier(v, s)));
            }
            using (Pen curve = new Pen(Color.FromArgb(52, 98, 235), 2.2f)) g.DrawLines(curve, pts);

            if (MarkerSpeed >= 0)
            {
                double v = Math.Min(MarkerSpeed, MaxSpeed);
                float cx = X(v), cy = Y(Accel.Multiplier(MarkerSpeed, s));
                using (SolidBrush dot = new SolidBrush(Color.FromArgb(255, 140, 0))) g.FillEllipse(dot, cx - 5, cy - 5, 10, 10);
            }
            using (Pen border = new Pen(Color.FromArgb(70, SystemColors.WindowText))) g.DrawRectangle(border, plot);
        }
    }

    internal static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "SilkyScroll";

        public static bool IsEnabled()
        {
            if (Program.DocsMode) return false; // pictures for the docs show the default

            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, false))
            {
                return k != null && k.GetValue(Name) != null;
            }
        }

        // Starts the installed copy if there is one, otherwise this one; in the tray, without a window.
        public static void Set(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                string exe = Installer.IsInstalled ? Installer.InstalledExe : Application.ExecutablePath;
                if (on) k.SetValue(Name, "\"" + exe + "\" --tray");
                else if (k.GetValue(Name) != null) k.DeleteValue(Name);
            }
        }
    }
}
