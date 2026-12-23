// The little card above the taskbar. Never takes focus and clicks pass through it.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace AirPodsHandoff
{
    enum Glyph { None, Check, Muted, Alert }

    class PopupWindow : Form
    {
        const int Shadow = 14, SlideMs = 180, FadeMs = 160;
        readonly Timer tick = new Timer { Interval = 15 };
        readonly Stopwatch shown = new Stopwatch(), leaving = new Stopwatch();
        string title, line; Glyph glyph; bool pulse, error; int stayMs; float dpi = 1; Rectangle area; Theme theme; bool motion;

        public PopupWindow()
        {
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual; Text = "AirPods Handoff";
            tick.Tick += delegate { Step(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { CreateParams p = base.CreateParams; p.ExStyle |= 0x80000 | 0x20 | 0x8000000 | 0x80 | 0x8; return p; } // layered, click-through, no-activate, tool window, topmost
        }

        /// stay = 0 keeps the card up until the next message.
        public void Say(string title, string line, Glyph glyph, bool pulse, bool error, int stay)
        {
            this.title = title; this.line = line; this.glyph = glyph; this.pulse = pulse; this.error = error; stayMs = stay;
            theme = Theme.Current();
            int anim; motion = !Win32.SystemParametersInfo(0x1042, 0, out anim, 0) || anim != 0; // "Animation effects" setting
            bool alreadyUp = Visible && !leaving.IsRunning;
            if (!alreadyUp)
            {
                Point c = Cursor.Position; area = Screen.FromPoint(c).WorkingArea;
                try { int x, y; if (Win32.GetDpiForMonitor(Win32.MonitorFromPoint(new Win32.PT(c.X, c.Y), 2), 0, out x, out y) == 0) dpi = x / 96f; } catch { dpi = 1; }
                shown.Reset();
            }
            leaving.Reset();
            // Keep the entry animation if we were already showing, but restart the hold time.
            entered = alreadyUp; shown.Restart();
            Step();
            if (!Visible) Show();
            Step(); tick.Start();
        }
        bool entered;

        void Step()
        {
            double t = shown.ElapsedMilliseconds, k = 1, a = 1;
            if (!entered && motion) { k = Math.Min(1, t / SlideMs); k = 1 - Math.Pow(1 - k, 3); a = k; }
            if (stayMs > 0 && t > stayMs && !leaving.IsRunning) leaving.Restart();
            if (leaving.IsRunning)
            {
                double f = motion ? leaving.ElapsedMilliseconds / (double)FadeMs : 1;
                if (f >= 1) { tick.Stop(); leaving.Reset(); Hide(); return; }
                a = 1 - f;
            }
            double icon = pulse && motion ? 0.65 + 0.35 * Math.Cos(t / 1400.0 * Math.PI * 2) : 1;
            using (Bitmap b = Render(theme, title, line, glyph, error, dpi, icon))
            {
                int x = area.Right - b.Width - (int)((12 - Shadow) * dpi); // bottom right, like notifications
                int y = area.Bottom - b.Height - (int)((12 - Shadow) * dpi) + (int)((1 - k) * 24 * dpi);
                Push(b, x, y, (byte)(255 * a));
            }
        }

        void Push(Bitmap b, int x, int y, byte alpha)
        {
            IntPtr screen = Win32.GetDC(IntPtr.Zero), dc = Win32.CreateCompatibleDC(screen), bmp = b.GetHbitmap(Color.FromArgb(0)), old = Win32.SelectObject(dc, bmp);
            try
            {
                var pos = new Win32.PT(x, y); var size = new Win32.PT(b.Width, b.Height); var zero = new Win32.PT(0, 0);
                var blend = new Win32.Blend { Op = 0, Flags = 0, Alpha = alpha, Format = 1 };
                Win32.UpdateLayeredWindow(Handle, screen, ref pos, ref size, dc, ref zero, 0, ref blend, 2);
            }
            finally { Win32.SelectObject(dc, old); Win32.DeleteObject(bmp); Win32.DeleteDC(dc); Win32.ReleaseDC(IntPtr.Zero, screen); }
        }

        public static Bitmap Render(Theme th, string title, string line, Glyph glyph, bool error, float d, double iconAlpha)
        {
            using (Font big = Draw.Font(14 * d)) using (Font small = Draw.Font(12 * d))
            using (var fmt = new StringFormat(StringFormat.GenericTypographic) { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                float tw;
                using (var probe = new Bitmap(1, 1)) using (Graphics g = Graphics.FromImage(probe))
                    tw = Math.Max(g.MeasureString(title, big, 9999, fmt).Width, g.MeasureString(line, small, 9999, fmt).Width) / d;
                float right = glyph == Glyph.None ? 18 : 46, w = Math.Max(240, Math.Min(360, 56 + tw + 4 + right)), h = 60;
                var b = new Bitmap((int)Math.Ceiling((w + Shadow * 2) * d), (int)Math.Ceiling((h + Shadow * 2) * d), PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    var card = new RectangleF(Shadow * d, Shadow * d, w * d, h * d);
                    for (int i = Shadow - 2; i > 0; i -= 2)
                    { RectangleF s = card; s.Inflate(i * d, i * d); s.Offset(0, 2 * d); using (GraphicsPath p = Draw.Round(s, (8 + i) * d)) using (var br = new SolidBrush(Color.FromArgb(th.Dark ? 11 : 6, 0, 0, 0))) g.FillPath(br, p); }
                    using (GraphicsPath p = Draw.Round(card, 8 * d)) using (var br = new SolidBrush(th.Back)) using (var pen = new Pen(th.Edge, d)) { g.FillPath(br, p); g.DrawPath(pen, p); }

                    bool on = glyph == Glyph.Check;
                    Color ic = on ? th.Accent : glyph == Glyph.None ? th.Text : th.Quiet;
                    Draw.Buds(g, card.X + 17 * d, card.Y + 18 * d, 24 * d, Color.FromArgb((int)(255 * iconAlpha), ic));
                    float tx = card.X + 56 * d, room = card.Width - (56 + right) * d;
                    using (var c1 = new SolidBrush(th.Text)) using (var c2 = new SolidBrush(th.Sub))
                    {
                        g.DrawString(title, big, c1, new RectangleF(tx, card.Y + 11 * d, room, 21 * d), fmt);
                        g.DrawString(line, small, c2, new RectangleF(tx, card.Y + 32 * d, room, 18 * d), fmt);
                    }
                    g.TranslateTransform(card.Right - 34 * d, card.Y + 21 * d); g.ScaleTransform(d, d); // 18 x 18 box
                    using (var pen = new Pen(on ? th.Accent : error ? th.Error : th.Quiet, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    {
                        if (glyph == Glyph.Check) g.DrawLines(pen, new[] { new PointF(3, 9.5f), new PointF(7, 13.5f), new PointF(15, 5) });
                        if (glyph == Glyph.Alert) { g.DrawEllipse(pen, 1.5f, 1.5f, 15, 15); g.DrawLine(pen, 9, 5.2f, 9, 9.6f); g.DrawLine(pen, 9, 12.6f, 9, 12.7f); }
                        if (glyph == Glyph.Muted)
                        {
                            g.DrawPolygon(pen, new[] { new PointF(1.5f, 6.5f), new PointF(4.5f, 6.5f), new PointF(8.5f, 3), new PointF(8.5f, 15), new PointF(4.5f, 11.5f), new PointF(1.5f, 11.5f) });
                            g.DrawLine(pen, 12, 6.8f, 16.4f, 11.2f); g.DrawLine(pen, 16.4f, 6.8f, 12, 11.2f);
                        }
                    }
                }
                return b;
            }
        }
    }
}
