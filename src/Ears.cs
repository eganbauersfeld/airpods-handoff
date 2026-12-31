// Ear detection. AirPods constantly broadcast a short Bluetooth LE status message that says, among other
// things, whether each one is in an ear. This listens for it while they are connected to this PC.
// Message layout checked against CAPod and OpenPods.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace AirPodsHandoff
{
    /// Turns raw broadcasts into "how many are in your ears", ignoring everyone else's AirPods.
    class EarTracker
    {
        const int LostMs = 3000, MinSignal = -72, MinSignalAgain = -62;
        readonly int model;             // Bluetooth product id, 0 = unknown
        readonly Action<int> changed;
        readonly HashSet<int> otherModels = new HashSet<int>();
        ulong address; int color = -1, seenAt, count = -1; bool locked;

        public EarTracker(int model, Action<int> changed) { this.model = model; this.changed = changed; }

        /// d = Apple manufacturer data, without the company id. now = milliseconds.
        public void Feed(ulong from, int signal, byte[] d, int now)
        {
            // Type 7 = AirPods status, 25 bytes, 1 = readable form.
            if (d == null || d.Length < 27 || d[0] != 7 || d[1] != 25 || d[2] != 1) return;
            int m = d[3] | d[4] << 8, status = d[5];
            if (model != 0 && m != model)
            {
                if (signal >= MinSignal && otherModels.Count < 10 && otherModels.Add(m)) Log.Write("ears: ignoring model " + m.ToString("x4"));
                return;
            }
            // Sent by the one sitting in the case: its idea of the other one is unreliable.
            if ((status & 0x40) != 0) return;

            if (!locked || from != address)
            {
                // The address changes every few minutes, so follow the closest matching pair.
                if (locked && now - seenAt < LostMs) return;
                if (signal < (color < 0 ? MinSignal : MinSignalAgain) || (color >= 0 && d[9] != color)) return;
                Log.Write("ears: following a signal at " + signal + " dBm");
                address = from; color = d[9]; locked = true;
            }
            seenAt = now;
            int n = ((status & 0x02) != 0 ? 1 : 0) + ((status & 0x08) != 0 ? 1 : 0);
            if ((status & 0x04) != 0) n = 0; else if ((status & 0x10) != 0) n = Math.Min(n, 1); // both / one in the case
            if (n == count) return;
            Log.Write("ears: " + count + " -> " + n + " (status " + status.ToString("X2") + ", " + signal + " dBm)");
            count = n; changed(n);
        }

        /// Product id from Windows' own device path. -1 = not Apple.
        public static int ModelOf(Headset h)
        {
            foreach (string f in h.Filters)
            {
                Match x = Regex.Match(f, @"vid&([0-9a-f]{8})_pid&([0-9a-f]{4})", RegexOptions.IgnoreCase);
                if (x.Success) return x.Groups[1].Value.EndsWith("004c", StringComparison.OrdinalIgnoreCase) ? Convert.ToInt32(x.Groups[2].Value, 16) : -1;
            }
            return h.Name.IndexOf("AirPods", StringComparison.OrdinalIgnoreCase) >= 0 ? 0 : -1;
        }
    }

    // TypedEventHandler<BluetoothLEAdvertisementWatcher, BluetoothLEAdvertisementReceivedEventArgs>
    [ComVisible(true), Guid("90eb4eca-d465-5ea0-a61c-033c8c5ecef2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAdvertHandler { [PreserveSig] int Invoke(IntPtr sender, IntPtr args); }

    /// Windows' Bluetooth LE listener, called through raw vtables like MediaPause.
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public class AdvertListener : IAdvertHandler
    {
        [DllImport("combase.dll")] static extern int RoActivateInstance(IntPtr cls, out IntPtr o);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Call(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetShort(IntPtr self, out short v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetLong(IntPtr self, out ulong v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int ById(IntPtr self, ushort id, out IntPtr v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int AddHandler(IntPtr self, IntPtr handler, out long token);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int RemoveHandler(IntPtr self, long token);

        public delegate void Got(ulong address, int signal, byte[] data);
        readonly Got got; IntPtr watcher; long token; bool complained;

        public AdvertListener(Got got) { this.got = got; }

        static IntPtr Create()
        {
            const string cls = "Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher";
            Rt.Init();
            IntPtr name = Rt.String(cls), o;
            try { Marshal.ThrowExceptionForHR(RoActivateInstance(name, out o)); } finally { Rt.FreeString(name); }
            try { return Rt.As(o, "a6ac336f-f3d3-4297-8d6c-c81ea6623f40"); } finally { Rt.Free(o); }
        }

        public void Start() { Start(Create()); }
        public void Start(IntPtr w)
        {
            watcher = w;
            IntPtr me = Marshal.GetComInterfaceForObject(this, typeof(IAdvertHandler));
            try { Marshal.ThrowExceptionForHR(Rt.Slot<AddHandler>(w, 19)(w, me, out token)); } finally { Marshal.Release(me); }
            Marshal.ThrowExceptionForHR(Rt.Slot<Call>(w, 17)(w));
        }

        /// False once Windows has given up, for example after Bluetooth was turned off.
        public bool Alive { get { int s = Rt.Int(watcher, 10); return s == 0 || s == 1; } }

        public void Stop()
        {
            IntPtr w = watcher; watcher = IntPtr.Zero;
            if (w == IntPtr.Zero) return;
            try { Rt.Slot<Call>(w, 18)(w); Rt.Slot<RemoveHandler>(w, 20)(w, token); } finally { Rt.Free(w); }
        }

        public int Invoke(IntPtr sender, IntPtr args)
        {
            IntPtr ad = IntPtr.Zero, list = IntPtr.Zero;
            try
            {
                ad = Rt.Ptr(args, 10);
                Marshal.ThrowExceptionForHR(Rt.Slot<ById>(ad, 13)(ad, 0x004C, out list)); // Apple
                int n = list == IntPtr.Zero ? 0 : Rt.Int(list, 7);
                if (n == 0) return 0;
                short signal; ulong from;
                Marshal.ThrowExceptionForHR(Rt.Slot<GetShort>(args, 6)(args, out signal));
                Marshal.ThrowExceptionForHR(Rt.Slot<GetLong>(args, 7)(args, out from));
                for (int i = 0; i < n; i++)
                {
                    IntPtr m = IntPtr.Zero, buf = IntPtr.Zero, raw = IntPtr.Zero;
                    try
                    {
                        m = Rt.At(list, i); buf = Rt.Ptr(m, 8);
                        int len = Rt.Int(buf, 7);
                        if (len <= 0 || len > 255) continue;
                        raw = Rt.As(buf, "905a0fef-bc53-11df-8c49-001e4fc686da"); // IBufferByteAccess
                        IntPtr p; Marshal.ThrowExceptionForHR(Rt.Slot<Rt.GetPtr>(raw, 3)(raw, out p));
                        var d = new byte[len]; Marshal.Copy(p, d, 0, len);
                        got(from, signal, d);
                    }
                    finally { Rt.Free(raw); Rt.Free(buf); Rt.Free(m); }
                }
            }
            catch (Exception e) { if (!complained) { complained = true; Log.Write("ears: could not read a broadcast: " + e.Message); } }
            finally { Rt.Free(list); Rt.Free(ad); }
            return 0;
        }
    }

    /// Listens only while asked to. Used from the audio worker thread.
    class EarWatch
    {
        readonly Action<int> changed; AdvertListener on; int model = -1; bool failed;
        public EarWatch(Action<int> changed) { this.changed = changed; }

        public void Set(int wanted) // -1 = stop
        {
            if (on != null)
            {
                bool alive = false; try { alive = on.Alive; } catch { }
                if (wanted == model && alive) return;
                try { on.Stop(); } catch (Exception e) { Log.Write("ears: stop: " + e.Message); }
                on = null; Log.Write("ears: stopped listening");
            }
            model = wanted;
            if (wanted < 0) { failed = false; return; }
            if (failed) return;
            try
            {
                object gate = new object();
                var t = new EarTracker(wanted, changed);
                var l = new AdvertListener(delegate(ulong a, int s, byte[] d) { lock (gate) t.Feed(a, s, d, Environment.TickCount); });
                l.Start(); on = l;
                Log.Write("ears: listening for model " + wanted.ToString("x4"));
            }
            catch (Exception e) { failed = true; Log.Write("ears: not available: " + e.Message); }
        }
    }
}
