// Talks to Windows audio. Everything here runs on the single background worker thread.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace AirPodsHandoff
{
    class Headset
    {
        public Guid Id;                 // Windows "container" id: one per physical device
        public string Name;
        public bool Connected;
        public bool MusicReady;         // the good-quality (A2DP) output is active
        public string MusicEndpoint;
        public bool NameFromMusic;
        public readonly List<string> Endpoints = new List<string>();
        public readonly HashSet<string> Filters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    abstract class AudioBackend
    {
        public Action Changed;
        public abstract void Start();
        public abstract List<Headset> List();
        public abstract void Send(Headset h, bool connect);
        public abstract bool IsDefaultOutput(Headset h);
        public abstract void MakeDefaultOutput(Headset h);
        public abstract List<string> MuteOthers(Headset h);
        /// Leaves only the output that is now the default muted. Returns true if it is muted.
        public abstract bool SettleMute(Headset gone, List<string> muted);
        public abstract void Unmute(IEnumerable<string> ids);
        public abstract int PauseMedia();
    }

    class WindowsAudio : AudioBackend, IMMNotificationClient
    {
        const int Render = 0, All = 2, Active = 1, AnyState = 15, ClsAll = 23;
        static Guid IID_Topology = new Guid("2a07407e-6497-4a18-9787-32f79bd0d98f");
        static Guid IID_Ks = new Guid("28f54685-06fd-11d2-b27a-00a0c9223196");
        static Guid IID_Volume = new Guid("5cdf2c82-841e-4546-9722-0cf74078229a");
        static readonly Guid BtAudio = new Guid("7fa06c40-b8f6-4c7e-8556-e8c33a12e54d");
        IMMDeviceEnumerator devices;

        public override void Start()
        {
            devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            Log.Hr("register notifications", devices.RegisterEndpointNotificationCallback(this));
        }

        void Notify() { Action a = Changed; if (a != null) a(); }
        public int OnDeviceStateChanged(string id, int state) { Notify(); return 0; }
        public int OnDeviceAdded(string id) { Notify(); return 0; }
        public int OnDeviceRemoved(string id) { Notify(); return 0; }
        public int OnDefaultDeviceChanged(int flow, int role, string id) { return 0; }
        public int OnPropertyValueChanged(string id, PropertyKey key) { return 0; }

        IEnumerable<IMMDevice> Endpoints(int flow, int mask)
        {
            IMMDeviceCollection c;
            if (devices.EnumAudioEndpoints(flow, mask, out c) != 0) yield break;
            int n; c.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d;
                if (c.Item(i, out d) == 0 && d != null) yield return d;
            }
        }

        public override List<Headset> List()
        {
            var found = new Dictionary<Guid, Headset>();
            foreach (int flow in new[] { 0, 1 })
                foreach (IMMDevice d in Endpoints(flow, AnyState))
                    try { AddEndpoint(found, d, flow == Render); }
                    catch (Exception e) { Log.Write("skipped an endpoint: " + e.Message); }
            return new List<Headset>(found.Values);
        }

        void AddEndpoint(Dictionary<Guid, Headset> found, IMMDevice d, bool render)
        {
            object o;
            if (d.Activate(ref IID_Topology, ClsAll, IntPtr.Zero, out o) != 0) return;
            var topo = (IDeviceTopology)o;
            int n; topo.GetConnectorCount(out n);
            for (int i = 0; i < n; i++)
            {
                IConnector c; string filter;
                if (topo.GetConnector(i, out c) != 0 || c == null) continue;
                if (c.GetDeviceIdConnectedTo(out filter) != 0 || filter == null) continue;
                // bthenum = music (A2DP), bthhfenum = calls (hands-free)
                if (!filter.StartsWith(@"{2}.\\?\bth", StringComparison.OrdinalIgnoreCase)) continue;
                bool music = filter.IndexOf("bthhfenum", StringComparison.OrdinalIgnoreCase) < 0;

                IPropertyStore props;
                if (d.OpenPropertyStore(0, out props) != 0) return;
                Guid container = ReadGuid(props, PropertyKey.ContainerId);
                if (container == Guid.Empty) return;
                string id; int state;
                d.GetId(out id); d.GetState(out state);

                Headset h;
                if (!found.TryGetValue(container, out h))
                    found[container] = h = new Headset { Id = container, Name = CleanName(ReadString(props, PropertyKey.FriendlyName)), NameFromMusic = music && render };
                else if (music && render && !h.NameFromMusic)
                { h.Name = CleanName(ReadString(props, PropertyKey.FriendlyName)); h.NameFromMusic = true; }

                h.Filters.Add(filter);
                if (!render) continue;
                h.Endpoints.Add(id);
                if (state == Active) h.Connected = true;
                if (music)
                {
                    if (h.MusicEndpoint == null || state == Active) h.MusicEndpoint = id;
                    if (state == Active) h.MusicReady = true;
                }
            }
        }

        // "Headphones (Sam's AirPods Pro)" -> "Sam's AirPods Pro"
        public static string CleanName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "Headphones";
            int a = s.IndexOf('('), b = s.LastIndexOf(')');
            if (a >= 0 && b > a + 1) s = s.Substring(a + 1, b - a - 1);
            foreach (string tail in new[] { " Hands-Free AG Audio", " Hands-Free", " Stereo" })
                if (s.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - tail.Length);
            return s.Trim();
        }

        static string ReadString(IPropertyStore p, PropertyKey k)
        {
            PropVariant v;
            if (p.GetValue(ref k, out v) != 0) return null;
            try { return v.Vt == PropVariant.VT_LPWSTR ? Marshal.PtrToStringUni(v.P1) : null; }
            finally { Win32.PropVariantClear(ref v); }
        }

        static Guid ReadGuid(IPropertyStore p, PropertyKey k)
        {
            PropVariant v;
            if (p.GetValue(ref k, out v) != 0) return Guid.Empty;
            try { return v.Vt == PropVariant.VT_CLSID && v.P1 != IntPtr.Zero ? (Guid)Marshal.PtrToStructure(v.P1, typeof(Guid)) : Guid.Empty; }
            finally { Win32.PropVariantClear(ref v); }
        }

        public override void Send(Headset h, bool connect)
        {
            foreach (string filter in h.Filters)
                try
                {
                    IMMDevice d; object o;
                    int hr = devices.GetDevice(filter, out d);
                    if (hr != 0) { Log.Hr("open " + filter, hr); continue; }
                    hr = d.Activate(ref IID_Ks, ClsAll, IntPtr.Zero, out o);
                    if (hr != 0) { Log.Hr("control " + filter, hr); continue; }
                    // Id 0 = KSPROPERTY_ONESHOT_RECONNECT, 1 = KSPROPERTY_ONESHOT_DISCONNECT. Flags 1 = GET.
                    var p = new KsProperty { Set = BtAudio, Id = connect ? 0u : 1u, Flags = 1 };
                    int ret;
                    hr = ((IKsControl)o).KsProperty(ref p, Marshal.SizeOf(typeof(KsProperty)), IntPtr.Zero, 0, out ret);
                    Log.Hr((connect ? "reconnect " : "disconnect ") + filter, hr);
                }
                catch (Exception e) { Log.Write("send failed: " + e.Message); }
        }

        string DefaultId(int role)
        {
            IMMDevice d; string id;
            if (devices.GetDefaultAudioEndpoint(Render, role, out d) != 0 || d == null) return null;
            d.GetId(out id); return id;
        }

        public override bool IsDefaultOutput(Headset h)
        {
            return h.Endpoints.Contains(DefaultId(0) ?? "") || h.Endpoints.Contains(DefaultId(1) ?? "");
        }

        public override void MakeDefaultOutput(Headset h)
        {
            if (h.MusicEndpoint == null || !h.MusicReady) return;
            if (DefaultId(0) == h.MusicEndpoint && DefaultId(1) == h.MusicEndpoint) return;
            try
            {
                var pc = (IPolicyConfig)new PolicyConfigClient();
                // Roles 0 and 1 are normal sound and media. Role 2 (calls) and all mics are left alone.
                Log.Hr("set default 0", pc.SetDefaultEndpoint(h.MusicEndpoint, 0));
                Log.Hr("set default 1", pc.SetDefaultEndpoint(h.MusicEndpoint, 1));
            }
            catch (Exception e) { Log.Write("set default failed: " + e.Message); }
        }

        static IAudioEndpointVolume Volume(IMMDevice d)
        {
            object o;
            return d.Activate(ref IID_Volume, ClsAll, IntPtr.Zero, out o) == 0 ? (IAudioEndpointVolume)o : null;
        }

        public override List<string> MuteOthers(Headset h)
        {
            var changed = new List<string>();
            foreach (IMMDevice d in Endpoints(Render, Active))
                try
                {
                    string id; int was; d.GetId(out id);
                    if (h.Endpoints.Contains(id)) continue;
                    IAudioEndpointVolume v = Volume(d);
                    if (v == null || v.GetMute(out was) != 0 || was != 0) continue;
                    if (v.SetMute(1, IntPtr.Zero) >= 0) changed.Add(id);
                }
                catch (Exception e) { Log.Write("mute failed: " + e.Message); }
            return changed;
        }

        public override bool SettleMute(Headset gone, List<string> muted)
        {
            var keep = new HashSet<string>();
            // Windows can take a moment to move the default output off the headphones.
            for (int i = 0; i < 15; i++)
            {
                keep.Clear(); bool moved = true;
                foreach (int role in new[] { 0, 1 })
                {
                    string id = DefaultId(role);
                    if (id == null || gone.Endpoints.Contains(id)) moved = false; else keep.Add(id);
                }
                if (moved) break;
                Thread.Sleep(100);
            }
            // Never settled: stay quiet rather than risk a blast of sound.
            if (keep.Count == 0) { Log.Write("no new default output, leaving speakers muted"); return muted.Count > 0; }
            bool ok = true;
            foreach (string id in keep)
            {
                IMMDevice d; int m;
                IAudioEndpointVolume v = devices.GetDevice(id, out d) == 0 ? Volume(d) : null;
                if (v == null) { ok = false; continue; }
                v.SetMute(1, IntPtr.Zero);
                if (v.GetMute(out m) != 0 || m == 0) ok = false;
            }
            var restore = new List<string>();
            foreach (string id in muted) if (!keep.Contains(id)) restore.Add(id);
            Unmute(restore);
            return ok;
        }

        public override void Unmute(IEnumerable<string> ids)
        {
            foreach (string id in ids)
                try
                {
                    IMMDevice d;
                    if (devices.GetDevice(id, out d) != 0) continue;
                    IAudioEndpointVolume v = Volume(d);
                    if (v != null) v.SetMute(0, IntPtr.Zero);
                }
                catch (Exception e) { Log.Write("unmute failed: " + e.Message); }
        }

        public override int PauseMedia()
        {
            try { return MediaPause.PauseAll(); }
            catch (Exception e) { Log.Write("pause failed: " + e.Message); return 0; }
        }
    }

    /// Fake headphones, for testing the app without Bluetooth: AirPodsHandoff.exe --simulate (or --simulate-fail)
    class SimulatedAudio : AudioBackend
    {
        readonly bool fail; volatile bool on; Timer t;
        public SimulatedAudio(bool fail) { this.fail = fail; }
        public override void Start() { }
        public override List<Headset> List()
        {
            var h = new Headset { Id = new Guid("11111111-2222-3333-4444-555555555555"), Name = "AirPods Pro", Connected = on, MusicReady = on, MusicEndpoint = "sim" };
            return new List<Headset> { h };
        }
        public override void Send(Headset h, bool connect)
        {
            Log.Write("simulate " + (connect ? "reconnect" : "disconnect"));
            if (connect && fail) return;
            t = new Timer(delegate { on = connect; if (Changed != null) Changed(); }, null, connect ? 1500 : 200, Timeout.Infinite);
        }
        public override bool IsDefaultOutput(Headset h) { return on; }
        public override void MakeDefaultOutput(Headset h) { }
        public override List<string> MuteOthers(Headset h) { Log.Write("simulate mute"); return new List<string>(); }
        public override bool SettleMute(Headset gone, List<string> m) { return true; }
        public override void Unmute(IEnumerable<string> ids) { Log.Write("simulate unmute"); }
        public override int PauseMedia() { Log.Write("simulate pause"); return 1; }
    }
}
