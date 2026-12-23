// The grab / release logic. One worker thread does all the slow work so the UI never freezes.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace AirPodsHandoff
{
    enum Status { Connecting, Connected, Releasing, Released, ReleasedMuted, ConnectFailed, ReleaseFailed, NoDevice, PickDevice }

    class Handoff
    {
        readonly AudioBackend audio; readonly Settings settings; readonly SynchronizationContext ui;
        readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        readonly Timer debounce;
        int busy;

        public event Action<Status, string> Popup;       // status, device name
        public event Action<List<Headset>, Headset> Updated; // all devices, chosen one

        public Handoff(AudioBackend audio, Settings settings, SynchronizationContext ui)
        {
            this.audio = audio; this.settings = settings; this.ui = ui;
            debounce = new Timer(delegate { work.Add(Refresh); });
            audio.Changed = delegate { debounce.Change(300, Timeout.Infinite); };
            var t = new Thread(Run) { IsBackground = true, Name = "audio" };
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
            work.Add(audio.Start); work.Add(Refresh);
        }

        void Run()
        {
            foreach (Action a in work.GetConsumingEnumerable())
                try { a(); } catch (Exception e) { Log.Write("error: " + e); }
        }

        void Say(Status s, string name) { ui.Post(delegate { if (Popup != null) Popup(s, name); }, null); }
        public void RefreshSoon() { work.Add(Refresh); }

        void Refresh()
        {
            List<Headset> all = audio.List();
            Publish(all, Choose(all));
        }

        void Publish(List<Headset> all, Headset me) { ui.Post(delegate { if (Updated != null) Updated(all, me); }, null); }

        Headset Choose(List<Headset> all)
        {
            Headset h = all.Find(delegate(Headset x) { return x.Id == settings.DeviceId; });
            // Pairing again gives a new id, so fall back to the name.
            if (h == null && settings.DeviceName != null) h = all.Find(delegate(Headset x) { return x.Name == settings.DeviceName; });
            if (h == null && settings.DeviceId == Guid.Empty)
            {
                List<Headset> pods = all.FindAll(delegate(Headset x) { return x.Name.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) >= 0; });
                if (pods.Count == 1) h = pods[0];
            }
            if (h != null && (h.Id != settings.DeviceId || h.Name != settings.DeviceName))
            { settings.DeviceId = h.Id; settings.DeviceName = h.Name; settings.Save(); Log.Write("using " + h.Name); }
            return h;
        }

        public void Pick(Headset h) { settings.DeviceId = h.Id; settings.DeviceName = h.Name; settings.Save(); RefreshSoon(); }

        /// Hotkey or tray click. Extra presses while one is running are ignored.
        public void Toggle()
        {
            if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return;
            work.Add(delegate
            {
                try
                {
                    List<Headset> all = audio.List();
                    Headset h = Choose(all);
                    if (h == null) { Say(all.Count == 0 ? Status.NoDevice : Status.PickDevice, null); return; }
                    if (h.Connected) Release(h, false); else Grab(h);
                }
                finally { Interlocked.Exchange(ref busy, 0); Refresh(); }
            });
        }

        /// Lock or sleep. Waits up to maxWait ms so sleep does not cut it off.
        public void AutoRelease(string why, int maxWait)
        {
            var done = new ManualResetEvent(false);
            work.Add(delegate
            {
                try
                {
                    Headset h = Choose(audio.List());
                    if (h != null && h.Connected) { Log.Write("auto release: " + why); Release(h, true); Refresh(); }
                }
                finally { done.Set(); }
            });
            if (maxWait > 0) done.WaitOne(maxWait);
        }

        Headset Find(Guid id) { return audio.List().Find(delegate(Headset x) { return x.Id == id; }); }

        Headset WaitFor(Guid id, bool connected, int ms)
        {
            int start = Environment.TickCount;
            while (true)
            {
                Headset h = Find(id);
                if (h != null && h.Connected == connected) return h;
                if (Environment.TickCount - start >= ms) return null;
                Thread.Sleep(150);
            }
        }

        void Grab(Headset h)
        {
            Log.Write("grab " + h.Name);
            Say(Status.Connecting, h.Name);
            Headset now = null;
            for (int attempt = 0; attempt < 2 && now == null; attempt++) { audio.Send(h, true); now = WaitFor(h.Id, true, 6000); }
            if (now == null) { Log.Write("grab failed"); Say(Status.ConnectFailed, h.Name); return; }
            // Calls can connect a moment before music does.
            for (int i = 0; i < 20 && !now.MusicReady; i++) { Thread.Sleep(150); now = Find(h.Id) ?? now; }
            audio.MakeDefaultOutput(now);
            Log.Write("connected, music " + now.MusicReady);
            Say(Status.Connected, h.Name);
        }

        void Release(Headset h, bool quiet)
        {
            Log.Write("release " + h.Name);
            // Only pause and mute if sound was actually going to these headphones.
            bool inUse = audio.IsDefaultOutput(h);
            var muted = new List<string>();
            // Mute first, so nothing can blast out in the gap.
            if (inUse) { muted = audio.MuteOthers(h); audio.PauseMedia(); }
            Headset now = null;
            for (int attempt = 0; attempt < 2 && now == null; attempt++) { audio.Send(h, false); now = WaitFor(h.Id, false, 3000); }
            if (now == null)
            {
                audio.Unmute(muted);
                Log.Write("release failed");
                if (!quiet) Say(Status.ReleaseFailed, h.Name);
                return;
            }
            bool isMuted = inUse && audio.SettleMute(h, muted);
            Log.Write("released, muted " + isMuted);
            if (!quiet) Say(isMuted ? Status.ReleasedMuted : Status.Released, h.Name);
        }
    }
}
