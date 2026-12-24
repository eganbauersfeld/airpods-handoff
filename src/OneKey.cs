// The one-press key. Laptop top-row keys either send a special key (volume, media) or a Win shortcut
// (the display key sends Win+P), which normal hotkeys can't claim, so this uses a keyboard hook.
// It only compares each press with the chosen key. Nothing typed is ever stored or logged.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AirPodsHandoff
{
    class OneKey
    {
        public const int Win = 0x10000, DisplayKey = Win | 0x50; // Win+P
        public volatile int Key;            // 0 = off
        public volatile Action<int, bool> Learn; // while set, keys go here instead: (key, usable)
        public event Action Pressed;

        delegate IntPtr HookProc(int code, IntPtr msg, IntPtr data);
        [StructLayout(LayoutKind.Sequential)] struct KeyInfo { public int Vk, Scan, Flags, Time; public IntPtr Extra; }
        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, int thread);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr msg, IntPtr data);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, int flags, IntPtr extra);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

        static readonly IntPtr Ours = new IntPtr(0x41504844);
        readonly HookProc proc; readonly SynchronizationContext ui;
        int heldVk, heldTime;

        public OneKey(int key, SynchronizationContext ui)
        {
            Key = key; this.ui = ui; proc = Hook;
            // Own thread, so a busy UI can never slow down typing.
            var t = new Thread(delegate()
            {
                IntPtr h = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
                Log.Write("one-press key " + Name(Key) + (h != IntPtr.Zero ? " ok" : " unavailable, error " + Marshal.GetLastWin32Error()));
                if (h != IntPtr.Zero) Application.Run();
            }) { IsBackground = true, Name = "one key" };
            t.SetApartmentState(ApartmentState.STA); t.Start();
        }

        static bool Down(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }

        // Special keys on their own, or anything held with Win.
        static bool Usable(int k)
        {
            int vk = k & 0xFFFF;
            return (k & Win) != 0 || (vk >= 0xA6 && vk <= 0xB7) || (vk >= 0x7C && vk <= 0x87) || vk == 0x2C || vk == 0x13 || vk == 0x91;
        }

        IntPtr Hook(int code, IntPtr msg, IntPtr data)
        {
            try { if (code == 0 && Handle((int)msg, (KeyInfo)Marshal.PtrToStructure(data, typeof(KeyInfo)))) return new IntPtr(1); }
            catch (Exception e) { Log.Write("one key: " + e.Message); }
            return CallNextHookEx(IntPtr.Zero, code, msg, data);
        }

        /// True = swallow this event.
        bool Handle(int msg, KeyInfo k)
        {
            if (k.Extra == Ours) return false;
            bool down = msg == 0x100 || msg == 0x104;
            if (!down)
            {
                if (k.Vk != heldVk) return false;
                heldVk = 0; return true;
            }
            if (k.Vk == heldVk && k.Time - heldTime < 1000) { heldTime = k.Time; return true; } // key repeat
            if ((k.Vk >= 0xA0 && k.Vk <= 0xA5) || (k.Vk >= 0x10 && k.Vk <= 0x12) || k.Vk == 0x5B || k.Vk == 0x5C) return false;
            Action<int, bool> learn = Learn;
            if (learn == null && (Key == 0 || k.Vk != (Key & 0xFFFF))) return false;

            bool win = Down(0x5B) || Down(0x5C), others = Down(0x10) || Down(0x11) || Down(0x12);
            int pressed = k.Vk | (win ? Win : 0);
            if (learn != null)
            {
                bool ok = Usable(pressed) && !others;
                if (!ok && (k.Vk == 0x0D || k.Vk == 0x1B || k.Vk == 0x09 || k.Vk == 0x20)) return false; // let the dialog work
                ui.Post(delegate { learn(pressed, ok); }, null);
                if (!ok) return false;
            }
            else
            {
                if (pressed != Key || others) return false;
                ui.Post(delegate { if (Pressed != null) Pressed(); }, null);
            }
            heldVk = k.Vk; heldTime = k.Time;
            // Windows never sees the P, so without a harmless extra key it would open Start when Win lifts.
            if (win) { keybd_event(0xE8, 0, 0, Ours); keybd_event(0xE8, 0, 2, Ours); }
            return true;
        }

        public static string Name(int k)
        {
            if (k == 0) return "off";
            if (k == DisplayKey) return "display key (Win+P)";
            string s = HotkeyWindow.Name((Keys)(k & 0xFFFF));
            return (k & Win) != 0 ? "Win+" + s : s;
        }
    }

    class OneKeyDialog : Form
    {
        public int Choice; readonly OneKey source; readonly Label show = new Label(), tip = new Label();
        readonly System.Windows.Forms.Timer quiet = new System.Windows.Forms.Timer { Interval = 8000 };
        const string Start = "Press the key you want. Don't hold Fn.";

        public OneKeyDialog(OneKey source)
        {
            this.source = source; Choice = source.Key;
            AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi; Font = new Font("Segoe UI", 9f);
            Text = "Change one-press key"; ClientSize = new Size(340, 166); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; TopMost = true;
            tip.SetBounds(16, 14, 308, 36); tip.Text = Start;
            show.SetBounds(16, 56, 308, 36); show.Font = new Font("Segoe UI", 14f); show.TextAlign = ContentAlignment.MiddleCenter; show.Text = OneKey.Name(Choice);
            var off = new Button { Text = "Turn off", DialogResult = DialogResult.OK, Location = new Point(16, 122), Size = new Size(80, 28) };
            off.Click += delegate { Choice = 0; };
            var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, Location = new Point(158, 122), Size = new Size(80, 28) };
            var no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(244, 122), Size = new Size(80, 28) };
            Controls.AddRange(new Control[] { tip, show, ok, no, off }); CancelButton = no;
            quiet.Tick += delegate { tip.Text = "Nothing detected yet. Your laptop's own software may be handling that key, so try another."; };
            Shown += delegate { Win32.SetForegroundWindow(Handle); ok.Focus(); source.Learn = Got; quiet.Start(); };
            FormClosed += delegate { source.Learn = null; quiet.Dispose(); };
        }

        void Got(int key, bool usable)
        {
            if (IsDisposed) return;
            quiet.Stop();
            if (usable) { Choice = key; show.Text = OneKey.Name(key); tip.Text = "Got it. This key will stop doing its normal job."; }
            else tip.Text = "That's a normal typing key. Pick a top-row key, without holding Fn.";
        }
    }
}
