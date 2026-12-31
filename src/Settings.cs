using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace AirPodsHandoff
{
    class Settings
    {
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AirPodsHandoff");
        static readonly string File_ = Path.Combine(Folder, "settings.txt");
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "AirPodsHandoff";

        public Guid DeviceId; public string DeviceName;
        public Keys Hotkey = Keys.Control | Keys.Alt | Keys.A;
        public bool FirstRun = true, IconShown;
        public int OneKey = AirPodsHandoff.OneKey.DisplayKey; public bool OneKeySaved;
        // Everything the settings window changes. Read by the worker thread too, so all volatile.
        public volatile bool EarDetection, Resume, SpeakersWhenBothOut, PauseOnRelease, MuteWhileInUse, MuteAfter, ReleaseOnLock, ReleaseOnSleep;
        public volatile int ResumeSeconds;  // how long after taking both out
        public Settings() { Defaults(); }
        public void Defaults()
        {
            EarDetection = false; // AirPods report only one side reliably, see README
            Resume = SpeakersWhenBothOut = PauseOnRelease = MuteWhileInUse = MuteAfter = ReleaseOnLock = ReleaseOnSleep = true;
            ResumeSeconds = 15; // same as iPhone
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(File_)) return s;
                s.FirstRun = false;
                foreach (string line in File.ReadAllLines(File_))
                {
                    int i = line.IndexOf('='); if (i < 0) continue;
                    string k = line.Substring(0, i), v = line.Substring(i + 1);
                    Guid g; int n;
                    if (k == "device" && Guid.TryParse(v, out g)) s.DeviceId = g;
                    else if (k == "name" && v != "") s.DeviceName = v;
                    else if (k == "onekey" && int.TryParse(v, out n)) { s.OneKey = n; s.OneKeySaved = true; }
                    else if (k == "ears") s.EarDetection = v != "0";
                    else if (k == "resume") s.Resume = v != "0";
                    else if (k == "resumeseconds" && int.TryParse(v, out n) && n > 0 && n <= 3600) s.ResumeSeconds = n;
                    else if (k == "bothoutspeakers") s.SpeakersWhenBothOut = v != "0";
                    else if (k == "pauseonrelease") s.PauseOnRelease = v != "0";
                    else if (k == "mutewhileinuse") s.MuteWhileInUse = v != "0";
                    else if (k == "muteafter") s.MuteAfter = v != "0";
                    else if (k == "releaseonlock") s.ReleaseOnLock = v != "0";
                    else if (k == "releaseonsleep") s.ReleaseOnSleep = v != "0";
                    else if (k == "iconshown") s.IconShown = v == "1";
                    else if (k == "hotkey" && int.TryParse(v, out n) && n != 0) s.Hotkey = (Keys)n;
                }
            }
            catch (Exception e) { Log.Write("settings not read: " + e.Message); }
            return s;
        }

        static string Bit(bool b) { return b ? "1" : "0"; }
        readonly object gate = new object();
        public static bool ReadOnly; // test mode must not touch real settings
        public void Save()
        {
            if (ReadOnly) return;
            lock (gate)
                try
                {
                    Directory.CreateDirectory(Folder);
                    File.WriteAllLines(File_, new[] { "device=" + DeviceId, "name=" + DeviceName, "hotkey=" + (int)Hotkey, "onekey=" + OneKey, "iconshown=" + Bit(IconShown),
                        "ears=" + Bit(EarDetection), "resume=" + Bit(Resume), "resumeseconds=" + ResumeSeconds, "bothoutspeakers=" + Bit(SpeakersWhenBothOut), "pauseonrelease=" + Bit(PauseOnRelease),
                        "mutewhileinuse=" + Bit(MuteWhileInUse), "muteafter=" + Bit(MuteAfter), "releaseonlock=" + Bit(ReleaseOnLock), "releaseonsleep=" + Bit(ReleaseOnSleep) });
                }
                catch (Exception e) { Log.Write("settings not saved: " + e.Message); }
        }

        /// Windows 11 hides new tray icons behind the ^ arrow. This flips the same per-app switch as
        /// Settings > Personalization > Taskbar > Other system tray icons, for this app only.
        public static bool ShowTrayIcon()
        {
            try
            {
                using (RegistryKey root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
                {
                    if (root == null) return false;
                    bool done = false;
                    foreach (string name in root.GetSubKeyNames())
                        using (RegistryKey k = root.OpenSubKey(name, true))
                        {
                            string exe = k == null ? null : k.GetValue("ExecutablePath") as string;
                            if (!string.Equals(exe, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)) continue;
                            k.SetValue("IsPromoted", 1, RegistryValueKind.DWord); done = true;
                        }
                    if (done) Log.Write("tray icon set to always show");
                    return done;
                }
            }
            catch (Exception e) { Log.Write("tray icon not promoted: " + e.Message); return false; }
        }

        public static bool StartWithWindows
        {
            get { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
            set
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    if (value) k.SetValue(RunName, "\"" + Application.ExecutablePath + "\""); else k.DeleteValue(RunName, false);
            }
        }
    }

    static class Log
    {
        public static readonly string Path_ = Path.Combine(Settings.Folder, "log.txt");
        static readonly object gate = new object();
        public static void Hr(string what, int hr) { Write(what + " -> 0x" + hr.ToString("X8")); }
        public static void Write(string s)
        {
            lock (gate)
                try
                {
                    Directory.CreateDirectory(Settings.Folder);
                    var f = new FileInfo(Path_);
                    if (f.Exists && f.Length > 300000) f.Delete();
                    File.AppendAllText(Path_, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff  ") + s + Environment.NewLine);
                }
                catch { }
        }
    }
}
