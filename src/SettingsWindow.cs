// The settings window. Every change applies and saves straight away, so there is no Save button.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace AirPodsHandoff
{
    class SettingsWindow : Form
    {
        const int Col = 356, Gap = 28, Pad = 24, RowH = 50, HeadH = 30;
        readonly Settings s; readonly bool simulated; readonly Theme t;
        readonly List<Action> sync = new List<Action>(); // re-reads every row from the settings
        bool syncing;

        public event Action Changed, PickOneKey, PickHotkey;

        public SettingsWindow(Settings settings, bool simulated, Theme look = null)
        {
            t = look ?? Theme.Current();
            s = settings; this.simulated = simulated;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f);
            Text = "AirPods Handoff settings"; BackColor = t.Back; ForeColor = t.Text;
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            int x = Pad, y = 14;
            Head("Pausing", x, ref y);
            Toggle("Pause when I take one out", "Unreliable: often misses one AirPod", x, ref y, delegate { return s.EarDetection; }, delegate(bool v) { s.EarDetection = v; }, null);
            Func<bool> ears = delegate { return s.EarDetection; };
            Toggle("Resume when I put one back", null, x, ref y, delegate { return s.Resume; }, delegate(bool v) { s.Resume = v; }, ears);
            Value("Resume after both were out", "If one goes back in within this time", x, ref y, delegate { return Span(s.ResumeSeconds); }, PickSeconds, delegate { return s.EarDetection && s.Resume; });
            Toggle("Switch to speakers when both are out", "Off keeps sound on the AirPods", x, ref y, delegate { return s.SpeakersWhenBothOut; }, delegate(bool v) { s.SpeakersWhenBothOut = v; }, ears);
            Toggle("Pause when I release them", null, x, ref y, delegate { return s.PauseOnRelease; }, delegate(bool v) { s.PauseOnRelease = v; }, null);
            y += 14;
            Head("Startup", x, ref y);
            Toggle("Start with Windows", null, x, ref y, delegate { return Settings.StartWithWindows; }, delegate(bool v) { if (!simulated) Settings.StartWithWindows = v; }, null);
            int left = y;

            x = Pad + Col + Gap; y = 14;
            Head("Muting", x, ref y);
            Toggle("Mute speakers while AirPods are in use", null, x, ref y, delegate { return s.MuteWhileInUse; }, delegate(bool v) { s.MuteWhileInUse = v; }, null);
            Toggle("Keep speakers muted afterwards", "Until you unmute them yourself", x, ref y, delegate { return s.MuteAfter; }, delegate(bool v) { s.MuteAfter = v; }, null);
            y += 14;
            Head("Release automatically", x, ref y);
            Toggle("When I lock the PC", null, x, ref y, delegate { return s.ReleaseOnLock; }, delegate(bool v) { s.ReleaseOnLock = v; }, null);
            Toggle("When the PC goes to sleep", null, x, ref y, delegate { return s.ReleaseOnSleep; }, delegate(bool v) { s.ReleaseOnSleep = v; }, null);
            y += 14;
            Head("Keys", x, ref y);
            Value("One-press key", null, x, ref y, delegate { return OneKey.Name(s.OneKey); }, delegate { if (PickOneKey != null) PickOneKey(); }, null);
            Value("Hotkey", null, x, ref y, delegate { return HotkeyWindow.Name(s.Hotkey); }, delegate { if (PickHotkey != null) PickHotkey(); }, null);

            y = Math.Max(left, y) + 14;
            var reset = new ValueRow(t) { Text = "Pausing, muting and release settings", Value = "Restore defaults" };
            reset.SetBounds(Pad - 8, y, Col * 2 + Gap + 16, 40);
            reset.Click += delegate { s.Defaults(); Apply(); };
            Controls.Add(reset);
            ClientSize = new Size(Pad * 2 + Col * 2 + Gap, y + 40 + 14);
            Sync();
            ResumeLayout(false); PerformAutoScale();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int dark = t.Dark ? 1 : 0; Win32.DwmSetWindowAttribute(Handle, 20, ref dark, 4); } catch { }
        }
        protected override void OnActivated(EventArgs e) { base.OnActivated(e); Sync(); } // startup can be changed elsewhere
        protected override bool ProcessCmdKey(ref Message m, Keys k) { if (k == Keys.Escape) { Close(); return true; } return base.ProcessCmdKey(ref m, k); }

        void Apply() { s.Save(); Sync(); if (Changed != null) Changed(); }
        void Sync() { syncing = true; try { foreach (Action a in sync) a(); } finally { syncing = false; } }

        void Head(string text, int x, ref int y)
        {
            Controls.Add(new Label { Text = text, UseMnemonic = false, ForeColor = t.Sub, Font = new Font("Segoe UI", 9f, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft, Bounds = new Rectangle(x, y, Col, HeadH) });
            y += HeadH;
        }

        void Toggle(string text, string note, int x, ref int y, Func<bool> get, Action<bool> set, Func<bool> usable)
        {
            var r = new ToggleRow(t) { Text = text, Note = note, AccessibleDescription = note, Bounds = new Rectangle(x - 8, y, Col + 16, RowH) };
            r.CheckedChanged += delegate { if (syncing) return; set(r.Checked); Apply(); };
            sync.Add(delegate { r.Checked = get(); r.Enabled = usable == null || usable(); });
            Controls.Add(r); y += RowH;
        }

        void Value(string text, string note, int x, ref int y, Func<string> get, Action pick, Func<bool> usable)
        {
            var r = new ValueRow(t) { Text = text, Note = note, AccessibleDescription = note, Bounds = new Rectangle(x - 8, y, Col + 16, RowH) };
            r.Click += delegate { from = r; pick(); if (!IsDisposed) Sync(); };
            sync.Add(delegate { r.Value = get(); r.Enabled = usable == null || usable(); });
            Controls.Add(r); y += RowH;
        }
        Control from; ContextMenuStrip menu;

        void PickSeconds()
        {
            if (menu != null) menu.Dispose();
            menu = new ContextMenuStrip { Renderer = new MenuLook(t), BackColor = t.Back, Font = Font };
            foreach (int n in new[] { 5, 15, 30, 60, 300 })
            {
                int choice = n;
                var i = new ToolStripMenuItem(Span(n)) { Checked = n == s.ResumeSeconds, Padding = new Padding(0, 4, 0, 4) };
                i.Click += delegate { s.ResumeSeconds = choice; Apply(); };
                menu.Items.Add(i);
            }
            menu.Show(from, new Point(from.Width, from.Height), ToolStripDropDownDirection.BelowLeft);
        }

        static string Span(int n) { return n % 60 != 0 ? n + " seconds" : n == 60 ? "1 minute" : n / 60 + " minutes"; }
        protected override void Dispose(bool d) { if (d && menu != null) menu.Dispose(); base.Dispose(d); }
    }

    /// Shared drawing for one line of the settings window.
    static class Row
    {
        // Control.DeviceDpi says 96 without an app.config, so ask the screen, as the form's own scaling does.
        static readonly float scale = ScreenScale();
        static float ScreenScale() { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f; }
        public static float Scale { get { return scale; } }

        public static void Paint(Graphics g, Control c, Theme t, string note, float right, bool hot, bool focus)
        {
            float d = Scale; g.Clear(t.Back);
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            var box = new RectangleF(d, d, c.Width - 2 * d - 1, c.Height - 2 * d - 1);
            if ((hot && c.Enabled) || focus)
                using (GraphicsPath p = Draw.Round(box, 5 * d)) using (var b = new SolidBrush(t.Hover)) using (var pen = new Pen(t.Text, 1.5f * d))
                { if (hot && c.Enabled) g.FillPath(b, p); if (focus) g.DrawPath(pen, p); }
            Color main = c.Enabled ? t.Text : Fade(t.Text, t.Back), sub = c.Enabled ? t.Sub : Fade(t.Sub, t.Back);
            var area = new RectangleF(8 * d, 0, c.Width - 16 * d - right, c.Height);
            using (Font big = Draw.Font(14 * d)) using (Font small = Draw.Font(12 * d)) using (var b1 = new SolidBrush(main)) using (var b2 = new SolidBrush(sub))
            using (var f = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
            {
                if (string.IsNullOrEmpty(note)) { g.DrawString(c.Text, big, b1, area, f); return; }
                float mid = c.Height / 2f;
                g.DrawString(c.Text, big, b1, new RectangleF(area.X, mid - 20 * d, area.Width, 21 * d), f);
                g.DrawString(note, small, b2, new RectangleF(area.X, mid + 1 * d, area.Width, 18 * d), f);
            }
        }
        public static Color Fade(Color a, Color b) { return Color.FromArgb((a.R * 2 + b.R * 3) / 5, (a.G * 2 + b.G * 3) / 5, (a.B * 2 + b.B * 3) / 5); }
    }

    /// A real check box underneath, so the keyboard and screen readers work, drawn as a switch.
    class ToggleRow : CheckBox
    {
        readonly Theme t; bool hot; public string Note;
        public ToggleRow(Theme t) { this.t = t; AutoSize = false; UseMnemonic = false; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            float d = Row.Scale; Graphics g = e.Graphics;
            Row.Paint(g, this, t, Note, 52 * d, hot, Focused && ShowFocusCues);
            var r = new RectangleF(Width - 48 * d, (Height - 20 * d) / 2, 40 * d, 20 * d);
            Color track = Checked ? t.Accent : t.Quiet; if (!Enabled) track = Row.Fade(track, t.Back);
            using (GraphicsPath p = Draw.Round(r, 10 * d))
                if (Checked) using (var b = new SolidBrush(track)) g.FillPath(b, p);
                else using (var pen = new Pen(track, 1.3f * d)) g.DrawPath(pen, p);
            float k = 12 * d, kx = Checked ? r.Right - k - 4 * d : r.X + 4 * d;
            using (var b = new SolidBrush(Checked ? (t.Dark ? Color.Black : Color.White) : track)) g.FillEllipse(b, kx, r.Y + 4 * d, k, k);
        }
    }

    /// A line with its current value in a small box on the right. Click to change it.
    class ValueRow : Button
    {
        readonly Theme t; bool hot; string value = ""; public string Note;
        public string Value { get { return value; } set { this.value = value; AccessibleName = Text + ": " + value; Invalidate(); } }
        public ValueRow(Theme t) { this.t = t; UseMnemonic = false; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            float d = Row.Scale; Graphics g = e.Graphics;
            using (Font f = Draw.Font(13 * d))
            using (var c = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap })
            {
                float w = g.MeasureString(value, f).Width + 18 * d;
                Row.Paint(g, this, t, Note, w + 8 * d, hot, Focused && ShowFocusCues);
                var r = new RectangleF(Width - 8 * d - w, (Height - 28 * d) / 2, w, 28 * d);
                using (GraphicsPath p = Draw.Round(r, 4 * d)) using (var fill = new SolidBrush(t.Hover)) using (var pen = new Pen(t.Edge, d)) { g.FillPath(fill, p); g.DrawPath(pen, p); }
                using (var b = new SolidBrush(Enabled ? t.Text : Row.Fade(t.Text, t.Back))) g.DrawString(value, f, b, r, c);
            }
        }
    }
}
