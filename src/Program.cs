using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("AirPods Handoff")]
[assembly: AssemblyProduct("AirPods Handoff")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace AirPodsHandoff
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (var one = new Mutex(true, "AirPodsHandoff.SingleInstance", out first))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!first) { MessageBox.Show("AirPods Handoff is already running. Look for the earbuds icon near the clock.", "AirPods Handoff"); return; }
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Log.Write("ui error: " + e.Exception); };
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
                bool sim = Array.IndexOf(args, "--simulate") >= 0, fail = Array.IndexOf(args, "--simulate-fail") >= 0;
                Settings.ReadOnly = sim || fail;
                Log.Write("start 1.5, Windows " + Environment.OSVersion.Version + (sim || fail ? ", simulated" : ""));
                using (var app = new App(sim || fail ? (AudioBackend)new SimulatedAudio(fail) : new WindowsAudio(), sim || fail)) Application.Run(app);
            }
        }
    }

    class App : ApplicationContext
    {
        readonly Settings settings = Settings.Load();
        readonly PopupWindow popup = new PopupWindow();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly HotkeyWindow hotkey = new HotkeyWindow();
        readonly OneKey oneKey;
        readonly Handoff handoff; readonly bool simulated;
        SettingsWindow window;
        List<Headset> all = new List<Headset>(); Headset me;

        public App(AudioBackend audio, bool simulated)
        {
            this.simulated = simulated;
            handoff = new Handoff(audio, settings, SynchronizationContext.Current);
            handoff.Popup += ShowStatus;
            handoff.Updated += delegate(List<Headset> a, Headset h) { all = a; me = h; UpdateTray(); };
            hotkey.Pressed += handoff.Toggle;
            oneKey = new OneKey(settings.OneKey, SynchronizationContext.Current);
            oneKey.Pressed += handoff.Toggle;
            tray.MouseClick += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) handoff.Toggle(); };
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e) { BuildMenu(); e.Cancel = false; };
            BuildMenu(); UpdateTray(); tray.Visible = true;

            if (!settings.IconShown) ShowIconOnce();

            SystemEvents.SessionSwitch += OnSession;
            SystemEvents.PowerModeChanged += OnPower;
            SystemEvents.UserPreferenceChanged += OnTheme;

            bool ok = hotkey.Set(settings.Hotkey);
            if (settings.FirstRun)
            {
                settings.Save();
                if (!simulated) Settings.StartWithWindows = true;
            }
            else if (!simulated && Settings.StartWithWindows) Settings.StartWithWindows = true; // follow the exe if it was moved
            bool newKey = !settings.OneKeySaved;
            if (newKey && !settings.FirstRun) settings.Save();
            if (!ok) popup.Say("AirPods Handoff", HotkeyWindow.Name(settings.Hotkey) + " is taken by another app", Glyph.Alert, false, true, 6000);
            else if (settings.FirstRun) popup.Say("AirPods Handoff is ready", "Press the " + OneKey.Name(settings.OneKey) + " to switch", Glyph.None, false, false, 5000);
            else if (newKey) popup.Say("AirPods Handoff updated", "Press the " + OneKey.Name(settings.OneKey) + " to switch", Glyph.None, false, false, 5000);
        }

        // Done once only, so hiding the icon later sticks. Windows needs a moment to register a new icon.
        void ShowIconOnce()
        {
            int tries = 0; var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += delegate
            {
                bool ok = Settings.ShowTrayIcon();
                if (ok) { settings.IconShown = true; settings.Save(); }
                if (ok || ++tries >= 6) { t.Stop(); t.Dispose(); }
            };
            t.Start();
        }

        void OnSession(object s, SessionSwitchEventArgs e) { if (e.Reason == SessionSwitchReason.SessionLock && settings.ReleaseOnLock) handoff.AutoRelease("locked", 0); }
        void OnPower(object s, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend) { if (settings.ReleaseOnSleep) handoff.AutoRelease("sleep", 1800); }
            else if (e.Mode == PowerModes.Resume) handoff.RefreshSoon();
        }
        void OnTheme(object s, UserPreferenceChangedEventArgs e) { if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color) UpdateTray(); }

        void ShowStatus(Status s, string name)
        {
            string n = name ?? "AirPods";
            switch (s)
            {
                case Status.Connecting: popup.Say(n, "Connecting...", Glyph.None, true, false, 0); break;
                case Status.Connected: popup.Say(n, "Connected to this PC", Glyph.Check, false, false, 2000); break;
                case Status.Released: popup.Say(n, "Released", Glyph.None, false, false, 2000); break;
                case Status.ReleasedMuted: popup.Say(n, "Released, speakers muted", Glyph.Muted, false, false, 2000); break;
                case Status.OnSpeakers: popup.Say(n, "Still connected, sound on speakers", Glyph.None, false, false, 2500); break;
                case Status.OnSpeakersMuted: popup.Say(n, "Still connected, speakers muted", Glyph.None, false, false, 2500); break;
                case Status.ConnectFailed: popup.Say(n, "Couldn't connect, try again", Glyph.Alert, false, true, 5000); break;
                case Status.ReleaseFailed: popup.Say(n, "Couldn't release, try again", Glyph.Alert, false, true, 5000); break;
                case Status.NoDevice: popup.Say("No headphones found", "Pair them in Bluetooth settings first", Glyph.Alert, false, true, 5000); break;
                case Status.PickDevice: popup.Say("Which headphones?", "Right-click the tray icon to choose", Glyph.Alert, false, false, 5000); break;
            }
        }

        void UpdateTray()
        {
            Icon old = tray.Icon;
            tray.Icon = Draw.TrayIcon(Theme.Current(), me != null && me.Connected);
            if (old != null) old.Dispose();
            string t = me == null ? "AirPods Handoff" : me.Name + (me.Connected ? ": on this PC" : ": released");
            tray.Text = t.Length > 63 ? t.Substring(0, 63) : t;
        }

        void BuildMenu()
        {
            ContextMenuStrip m = tray.ContextMenuStrip; Theme th = Theme.Current();
            m.Items.Clear(); m.Renderer = new MenuLook(th); m.BackColor = th.Back; m.Font = new Font("Segoe UI", 9f);
            bool on = me != null && me.Connected;
            var go = new ToolStripMenuItem(on ? "Release" : "Connect to this PC") { ShortcutKeyDisplayString = HotkeyWindow.Name(settings.Hotkey) };
            go.Click += delegate { handoff.Toggle(); };
            m.Items.Add(go);
            var pick = new ToolStripMenuItem("Headphones");
            foreach (Headset h in all)
            {
                Headset choice = h;
                var i = new ToolStripMenuItem(h.Name.Replace("&", "&&")) { Checked = me != null && me.Id == h.Id };
                i.Click += delegate { handoff.Pick(choice); };
                pick.DropDownItems.Add(i);
            }
            if (all.Count == 0) pick.DropDownItems.Add(new ToolStripMenuItem("None paired yet") { Enabled = false });
            var pair = new ToolStripMenuItem("Open Bluetooth settings"); pair.Click += delegate { Open("ms-settings:bluetooth"); };
            pick.DropDownItems.Add(new ToolStripSeparator()); pick.DropDownItems.Add(pair);
            m.Items.Add(pick);
            m.Items.Add(new ToolStripSeparator());
            var set = new ToolStripMenuItem("Settings..."); set.Click += delegate { OpenSettings(); }; m.Items.Add(set);
            var log = new ToolStripMenuItem("Open log"); log.Click += delegate { Open(Log.Path_); }; m.Items.Add(log);
            m.Items.Add(new ToolStripSeparator());
            var quit = new ToolStripMenuItem("Quit"); quit.Click += delegate { ExitThread(); }; m.Items.Add(quit);
            foreach (ToolStrip s in new ToolStrip[] { m, pick.DropDown })
            {
                foreach (ToolStripItem i in s.Items) if (!(i is ToolStripSeparator)) i.Padding = new Padding(0, 4, 0, 4);
                s.Renderer = m.Renderer; s.BackColor = th.Back;
                try { int round = 2; Win32.DwmSetWindowAttribute(s.Handle, 33, ref round, 4); } catch { }
            }
        }

        static void Open(string what)
        {
            try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); } catch (Exception e) { Log.Write("open: " + e.Message); }
        }

        void OpenSettings()
        {
            if (window != null && !window.IsDisposed) { window.WindowState = FormWindowState.Normal; window.Activate(); return; }
            window = new SettingsWindow(settings, simulated);
            window.Changed += handoff.RefreshSoon;
            window.PickOneKey += ChangeOneKey; window.PickHotkey += ChangeHotkey;
            window.Show(); Win32.SetForegroundWindow(window.Handle);
        }

        void ChangeOneKey()
        {
            using (var d = new OneKeyDialog(oneKey))
            {
                if (d.ShowDialog() != DialogResult.OK || d.Choice == settings.OneKey) return;
                oneKey.Key = settings.OneKey = d.Choice; settings.Save(); Log.Write("one-press key " + OneKey.Name(d.Choice));
                popup.Say(d.Choice == 0 ? "One-press key off" : "One-press key changed", d.Choice == 0 ? "Use " + HotkeyWindow.Name(settings.Hotkey) + " instead" : "Now " + OneKey.Name(d.Choice), Glyph.Check, false, false, 2500);
            }
        }

        void ChangeHotkey()
        {
            hotkey.Clear();
            using (var d = new HotkeyDialog(settings.Hotkey))
            {
                Keys old = settings.Hotkey;
                if (d.ShowDialog() == DialogResult.OK && d.Choice != old)
                {
                    if (hotkey.Set(d.Choice)) { settings.Hotkey = d.Choice; settings.Save(); popup.Say("Hotkey changed", "Now " + HotkeyWindow.Name(d.Choice), Glyph.Check, false, false, 2500); }
                    else { hotkey.Set(old); popup.Say("Hotkey not changed", HotkeyWindow.Name(d.Choice) + " is taken by another app", Glyph.Alert, false, true, 5000); }
                }
                else hotkey.Set(old);
            }
        }

        protected override void ExitThreadCore()
        {
            SystemEvents.SessionSwitch -= OnSession; SystemEvents.PowerModeChanged -= OnPower; SystemEvents.UserPreferenceChanged -= OnTheme;
            hotkey.Clear(); tray.Visible = false; tray.Dispose();
            base.ExitThreadCore();
        }
    }

    class HotkeyWindow : NativeWindow
    {
        public event Action Pressed;
        public HotkeyWindow() { CreateHandle(new CreateParams()); }
        public bool Set(Keys k)
        {
            Clear();
            uint m = 0x4000; // no repeat while held
            if ((k & Keys.Alt) != 0) m |= 1; if ((k & Keys.Control) != 0) m |= 2; if ((k & Keys.Shift) != 0) m |= 4;
            bool ok = Win32.RegisterHotKey(Handle, 1, m, (uint)(k & Keys.KeyCode));
            Log.Write("hotkey " + Name(k) + (ok ? " ok" : " unavailable"));
            return ok;
        }
        public void Clear() { Win32.UnregisterHotKey(Handle, 1); }
        protected override void WndProc(ref Message m) { if (m.Msg == 0x312 && Pressed != null) Pressed(); base.WndProc(ref m); }

        public static string Name(Keys k)
        {
            string s = "";
            if ((k & Keys.Control) != 0) s += "Ctrl+"; if ((k & Keys.Alt) != 0) s += "Alt+"; if ((k & Keys.Shift) != 0) s += "Shift+";
            Keys c = k & Keys.KeyCode;
            return s + (c >= Keys.D0 && c <= Keys.D9 ? ((char)c).ToString() : c.ToString());
        }
    }

    class HotkeyDialog : Form
    {
        public Keys Choice; readonly Label show = new Label();
        public HotkeyDialog(Keys now)
        {
            Choice = now; AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f);
            Text = "Change hotkey"; ClientSize = new Size(320, 150); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; TopMost = true;
            var tip = new Label { Text = "Press the keys you want, including Ctrl or Alt.", Location = new Point(16, 16), Size = new Size(290, 20) };
            show.SetBounds(16, 44, 288, 36); show.Font = new Font("Segoe UI", 14f); show.TextAlign = ContentAlignment.MiddleCenter; show.Text = HotkeyWindow.Name(now);
            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, Location = new Point(138, 106), Size = new Size(80, 28) };
            var no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(224, 106), Size = new Size(80, 28) };
            Controls.AddRange(new Control[] { tip, show, ok, no });
            Shown += delegate { Win32.SetForegroundWindow(Handle); };
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            Keys c = k & Keys.KeyCode;
            if (k == Keys.Escape || k == Keys.Enter || k == Keys.Tab || k == (Keys.Tab | Keys.Shift) || k == Keys.Space) return base.ProcessCmdKey(ref msg, k);
            if (c == Keys.ControlKey || c == Keys.Menu || c == Keys.ShiftKey || c == Keys.LWin || c == Keys.RWin) return true;
            bool strong = (k & (Keys.Control | Keys.Alt)) != 0 || (c >= Keys.F13 && c <= Keys.F24);
            if (strong) { Choice = k; show.Text = HotkeyWindow.Name(k); }
            return true;
        }
    }
}
