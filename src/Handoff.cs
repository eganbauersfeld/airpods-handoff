// The grab / release logic. One worker thread does all the slow work so the UI never freezes.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace AirPodsHandoff
{
    enum Status { Connecting, Connected, Releasing, Released, ReleasedMuted, ConnectFailed, ReleaseFailed, OnSpeakers, OnSpeakersMuted, NoDevice, PickDevice }

    class Handoff
    {
        readonly AudioBackend audio; readonly Settings settings; readonly SynchronizationContext ui;
        readonly BlockingCollection<Action> work = new BlockingCollection<Action>();
        readonly Timer debounce;
        readonly EarWatch ears;
        int busy;

        // Ear detection state. Only touched on the worker thread.
        int inEars = -1, bothOutAt; bool onSpeakers;
        List<string> pausedApps = new List<string>(), shielded = new List<string>();
        bool shield;    // the other outputs are muted
        bool inUse;     // sound was last seen going to the headphones
        int clockSkew; internal void SkipTime(int ms) { clockSkew += ms; } // for tests
        int Now { get { return Environment.TickCount + clockSkew; } }

        public event Action<Status, string> Popup;       // status, device name
        public event Action<List<Headset>, Headset> Updated; // all devices, chosen one

        public Handoff(AudioBackend audio, Settings settings, SynchronizationContext ui)
        {
            this.audio = audio; this.settings = settings; this.ui = ui;
            debounce = new Timer(delegate { work.Add(Refresh); });
            audio.Changed = delegate { debounce.Change(300, Timeout.Infinite); };
            ears = new EarWatch(delegate(int n) { work.Add(delegate { EarsChanged(n); }); });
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
            Headset me = Choose(all);
            bool here = me != null && me.Connected;
            if (here && audio.IsDefaultOutput(me))
            {
                inUse = true;
                if (settings.MuteWhileInUse && !shield) Shield(me);
                else if (!settings.MuteWhileInUse && shield) Unshield(); // just turned off in settings
            }
            else if (!here && (inUse || shield) && me != null)
                // Case, dead battery, or another device took them: Windows has moved sound to the speakers.
                Log.Write("headphones left, muted " + SoundLeft(me));
            if (!here || !settings.EarDetection) ForgetEars();
            if (audio is WindowsAudio) ears.Set(here && settings.EarDetection ? EarTracker.ModelOf(me) : -1);
            Publish(all, me);
        }

        /// Speakers are muted the whole time the headphones are the output, so however sound ends up
        /// back on them there is never a gap where something plays out loud.
        void Shield(Headset h)
        {
            foreach (string id in audio.MuteOthers(h)) if (!shielded.Contains(id)) shielded.Add(id);
            if (!shield) Log.Write("speakers muted while headphones are in use");
            shield = true;
        }

        /// Undoes Shield. Only touches what it muted, never something the user muted.
        void Unshield() { audio.Unmute(shielded); shield = false; shielded.Clear(); Log.Write("speakers unmuted"); }

        /// Sound has moved off the headphones. Returns true if the speakers are now muted.
        bool SoundLeft(Headset h)
        {
            bool muted = false;
            if (settings.MuteAfter) { muted = audio.SettleMute(h, shielded); shield = false; shielded.Clear(); }
            else if (shield) Unshield();
            inUse = false;
            return muted;
        }

        void ForgetEars() { inEars = -1; onSpeakers = false; pausedApps.Clear(); }

        /// Same rules as iPhone: one out pauses and putting it back resumes. Both out pauses and moves sound
        /// to the speakers, and only resumes if one goes back in within a short time (15 seconds unless changed).
        internal void EarsChanged(int n)
        {
            int before = inEars;
            if (!settings.EarDetection || n == before) return;
            inEars = n;
            if (before < 0) return; // first reading, nothing has changed yet
            Headset h = Choose(audio.List());
            if (h == null || !h.Connected) { ForgetEars(); return; }

            if (n < before)
            {
                if (audio.IsDefaultOutput(h))
                {
                    foreach (string app in audio.PauseMedia()) if (!pausedApps.Contains(app)) pausedApps.Add(app);
                    if (n == 0 && settings.SpeakersWhenBothOut)
                    {
                        if (settings.MuteAfter) Shield(h);
                        if (audio.UseSpeakers(h))
                        {
                            onSpeakers = true;
                            Say(SoundLeft(h) ? Status.OnSpeakersMuted : Status.OnSpeakers, h.Name);
                        }
                    }
                }
                if (n == 0) bothOutAt = Now;
                return;
            }
            if (onSpeakers) { audio.MakeDefaultOutput(h); onSpeakers = false; inUse = true; if (settings.MuteWhileInUse) Shield(h); }
            if (settings.Resume && pausedApps.Count > 0 && (before > 0 || Now - bothOutAt <= settings.ResumeSeconds * 1000)) audio.PlayMedia(pausedApps);
            pausedApps.Clear();
        }
        internal void Ears(int n) { work.Add(delegate { EarsChanged(n); }); }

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
            Log.Write("grab " + h.Name); ForgetEars();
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
            bool playingHere = audio.IsDefaultOutput(h);
            // Mute first, so nothing can blast out in the gap.
            if (playingHere && settings.MuteAfter) Shield(h);
            if (playingHere && settings.PauseOnRelease) audio.PauseMedia();
            Headset now = null;
            for (int attempt = 0; attempt < 2 && now == null; attempt++) { audio.Send(h, false); now = WaitFor(h.Id, false, 3000); }
            if (now == null)
            {
                Log.Write("release failed");
                if (!quiet) Say(Status.ReleaseFailed, h.Name);
                return;
            }
            ForgetEars();
            bool isMuted = playingHere && SoundLeft(h);
            if (!playingHere && shield) audio.RestoreOthers(shielded);
            shield = inUse = false; shielded.Clear();
            Log.Write("released, muted " + isMuted);
            if (!quiet) Say(isMuted ? Status.ReleasedMuted : Status.Released, h.Name);
        }
    }
}
