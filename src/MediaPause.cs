// Pauses (never toggles) whatever is playing, and can resume exactly what it paused, using the same Windows media controls as the volume flyout.
// Called through raw vtables so the app needs no extra libraries. Slot numbers come from
// Windows.Media.Control metadata; slots 0-5 are IInspectable.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace AirPodsHandoff
{
    /// Small helpers for calling Windows Runtime objects.
    static class Rt
    {
        [DllImport("combase.dll")] static extern int RoInitialize(int type);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr h, out int len);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int GetPtr(IntPtr self, out IntPtr v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int GetInt(IntPtr self, out int v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int GetByte(IntPtr self, out byte v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int GetAt(IntPtr self, int i, out IntPtr v);

        public static void Init() { RoInitialize(1); }
        public static T Slot<T>(IntPtr o, int slot) where T : class
        {
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn, typeof(T));
        }
        public static IntPtr Ptr(IntPtr o, int slot)
        {
            IntPtr r; Marshal.ThrowExceptionForHR(Slot<GetPtr>(o, slot)(o, out r));
            if (r == IntPtr.Zero) throw new InvalidOperationException("empty result");
            return r;
        }
        public static int Int(IntPtr o, int slot) { int r; Marshal.ThrowExceptionForHR(Slot<GetInt>(o, slot)(o, out r)); return r; }
        public static IntPtr At(IntPtr list, int i) { IntPtr r; Marshal.ThrowExceptionForHR(Slot<GetAt>(list, 6)(list, i, out r)); return r; }
        public static IntPtr As(IntPtr o, string id) { Guid g = new Guid(id); IntPtr r; Marshal.ThrowExceptionForHR(Marshal.QueryInterface(o, ref g, out r)); return r; }
        public static void Free(IntPtr o) { if (o != IntPtr.Zero) Marshal.Release(o); }
        public static IntPtr String(string s) { IntPtr h; Marshal.ThrowExceptionForHR(WindowsCreateString(s, s.Length, out h)); return h; }
        public static void FreeString(IntPtr h) { if (h != IntPtr.Zero) WindowsDeleteString(h); }
        public static string Text(IntPtr o, int slot)
        {
            IntPtr h; Marshal.ThrowExceptionForHR(Slot<GetPtr>(o, slot)(o, out h));
            try { int n; IntPtr p = WindowsGetStringRawBuffer(h, out n); return Marshal.PtrToStringUni(p, n); } finally { FreeString(h); }
        }
        public static void Wait(IntPtr op, int ms)
        {
            IntPtr info = As(op, "00000036-0000-0000-c000-000000000046");
            try
            {
                int end = Environment.TickCount + ms, s;
                while ((s = Int(info, 7)) == 0)
                {
                    if (Environment.TickCount - end > 0) throw new TimeoutException("media controls timed out");
                    Thread.Sleep(10);
                }
                if (s != 1) throw new InvalidOperationException("media controls status " + s);
            }
            finally { Free(info); }
        }
    }

    static class MediaPause
    {
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, out IntPtr factory);
        const int Playing = 4, Paused = 5, TryPlay = 10, TryPause = 11;

        /// Returns the apps that were paused, for PlayAgain.
        public static List<string> PauseAll() { return Each(Playing, TryPause, null); }
        public static int PlayAgain(List<string> apps) { return Each(Paused, TryPlay, apps).Count; }

        static List<string> Each(int state, int action, List<string> only)
        {
            Rt.Init();
            IntPtr name = IntPtr.Zero, factory = IntPtr.Zero, op = IntPtr.Zero, mgr = IntPtr.Zero, list = IntPtr.Zero;
            var done = new List<string>();
            try
            {
                name = Rt.String("Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager");
                Guid iid = new Guid("2050c4ee-11a0-57de-aed7-c97c70338245");
                Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, ref iid, out factory));
                op = Rt.Ptr(factory, 6);         // RequestAsync
                Rt.Wait(op, 800);
                mgr = Rt.Ptr(op, 8);             // GetResults
                list = Rt.Ptr(mgr, 7);           // GetSessions
                int n = Rt.Int(list, 7);         // Size
                for (int i = 0; i < n; i++)
                {
                    IntPtr s = IntPtr.Zero, info = IntPtr.Zero, p = IntPtr.Zero;
                    try
                    {
                        s = Rt.At(list, i);
                        string app = Rt.Text(s, 6);
                        if (only != null && !only.Contains(app)) continue;
                        info = Rt.Ptr(s, 9);     // GetPlaybackInfo
                        if (Rt.Int(info, 7) != state) continue;
                        p = Rt.Ptr(s, action);
                        Rt.Wait(p, 400);
                        byte ok;
                        Marshal.ThrowExceptionForHR(Rt.Slot<Rt.GetByte>(p, 8)(p, out ok));
                        if (ok != 0) done.Add(app);
                    }
                    catch (Exception e) { Log.Write("one player did not respond: " + e.Message); }
                    finally { Rt.Free(p); Rt.Free(info); Rt.Free(s); }
                }
                Log.Write("media sessions " + n + (action == TryPause ? ", paused " : ", resumed ") + done.Count);
            }
            finally { Rt.Free(list); Rt.Free(mgr); Rt.Free(op); Rt.Free(factory); Rt.FreeString(name); }
            return done;
        }
    }
}
