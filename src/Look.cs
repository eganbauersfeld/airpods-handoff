// Colors and drawing, matched to the Windows theme.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AirPodsHandoff
{
    class Theme
    {
        public bool Dark; public Color Back, Edge, Text, Sub, Hover, Accent, Error, Quiet;

        public static Theme Current()
        {
            bool dark = true; Color accent = Color.Empty;
            try
            {
                object v = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0);
                dark = !(v is int) || (int)v == 0;
                // Eight shades, light to dark, four bytes each (RGBA). 1 = light 2, 4 = dark 1.
                var p = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette", null) as byte[];
                int i = dark ? 4 : 16;
                if (p != null && p.Length >= 20) accent = Color.FromArgb(p[i], p[i + 1], p[i + 2]);
            }
            catch (Exception e) { Log.Write("theme: " + e.Message); }
            return Make(dark, accent);
        }

        public static Theme Make(bool dark, Color accent)
        {
            if (accent.IsEmpty) accent = dark ? Color.FromArgb(0x60, 0xCD, 0xFF) : Color.FromArgb(0x00, 0x5F, 0xB8);
            return dark
                ? new Theme { Dark = true, Back = C(0x2B2B2B), Edge = C(0x454545), Text = C(0xFFFFFF), Sub = C(0xC5C5C5), Hover = C(0x3A3A3A), Accent = accent, Error = C(0xFF99A4), Quiet = C(0x9A9A9A) }
                : new Theme { Dark = false, Back = C(0xF9F9F9), Edge = C(0xCFCFCF), Text = C(0x1A1A1A), Sub = C(0x5C5C5C), Hover = C(0xEBEBEB), Accent = accent, Error = C(0xC42B1C), Quiet = C(0x767676) };
        }
        static Color C(int rgb) { return Color.FromArgb(255, Color.FromArgb(rgb)); }
    }

    static class Draw
    {
        static readonly string Family = Pick("Segoe UI Variable Text", "Segoe UI");
        static string Pick(params string[] names)
        {
            foreach (string n in names) using (var f = new Font(n, 10)) if (f.Name == n) return n;
            return FontFamily.GenericSansSerif.Name;
        }
        public static Font Font(float px) { return new Font(Family, px, FontStyle.Regular, GraphicsUnit.Pixel); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath(); float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }

        /// A pair of earbuds filling a size x size box.
        public static void Buds(Graphics g, float x, float y, float size, Color c)
        {
            float u = size / 24f;
            using (var b = new SolidBrush(c))
                foreach (int side in new[] { 0, 1 })
                {
                    GraphicsState st = g.Save();
                    g.TranslateTransform(x + (side == 0 ? 0 : size), y); g.ScaleTransform(side == 0 ? u : -u, u);
                    using (var p = new GraphicsPath(FillMode.Winding))
                    {
                        // Round bud on the outside, stem on the inside, tipped slightly outward.
                        p.AddEllipse(0.6f, 2.2f, 9.6f, 9.2f);
                        using (GraphicsPath stem = Round(new RectangleF(6.9f, 5.2f, 3.3f, 16.6f), 1.65f)) p.AddPath(stem, false);
                        using (var m = new Matrix()) { m.RotateAt(7, new PointF(8.5f, 12)); p.Transform(m); }
                        g.FillPath(b, p);
                    }
                    g.Restore(st);
                }
        }

        public static Icon TrayIcon(Theme t, bool on)
        {
            int s = Math.Max(16, SystemInformation.SmallIconSize.Width);
            using (var bmp = new Bitmap(s, s))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                { g.SmoothingMode = SmoothingMode.AntiAlias; 
                    Buds(g, 0, 0, s, Color.FromArgb(on ? 255 : 105, t.Dark ? Color.White : Color.FromArgb(0x1A, 0x1A, 0x1A)));
                    if (on)
                    {
                        // Green dot = connected, with a clear ring cut around it so it reads at 16 px.
                        float d = s * 0.42f, x = s - d, ring = s / 16f;
                        g.CompositingMode = CompositingMode.SourceCopy;
                        using (var clear = new SolidBrush(Color.Transparent)) g.FillEllipse(clear, x - ring, x - ring, d + 2 * ring, d + 2 * ring);
                        g.CompositingMode = CompositingMode.SourceOver;
                        using (var dot = new SolidBrush(t.Dark ? Color.FromArgb(0x4C, 0xD9, 0x64) : Color.FromArgb(0x10, 0x8A, 0x3A))) g.FillEllipse(dot, x, x, d, d);
                    }
                }
                IntPtr h = bmp.GetHicon();
                try { using (Icon i = Icon.FromHandle(h)) return (Icon)i.Clone(); } finally { Win32.DestroyIcon(h); }
            }
        }
    }

    class MenuLook : ToolStripProfessionalRenderer
    {
        readonly Theme t;
        public MenuLook(Theme t) { this.t = t; RoundedEdges = false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) { e.Graphics.Clear(t.Back); }
        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        { using (var p = new Pen(t.Edge)) e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1); }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        { using (var p = new Pen(t.Edge)) e.Graphics.DrawLine(p, 8, e.Item.Height / 2, e.Item.Width - 8, e.Item.Height / 2); }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var b = new SolidBrush(t.Hover)) using (GraphicsPath p = Draw.Round(new RectangleF(4, 1, e.Item.Width - 9, e.Item.Height - 3), 4)) e.Graphics.FillPath(b, p);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e) { e.TextColor = e.Item.Enabled ? t.Text : t.Sub; base.OnRenderItemText(e); }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = t.Text; base.OnRenderArrow(e); }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; RectangleF r = e.ImageRectangle; float s = r.Width / 16f;
            using (var p = new Pen(t.Text, 1.5f * s)) e.Graphics.DrawLines(p, new[] { new PointF(r.X + 3 * s, r.Y + 8 * s), new PointF(r.X + 7 * s, r.Y + 12 * s), new PointF(r.X + 13 * s, r.Y + 4 * s) });
        }
    }
}
