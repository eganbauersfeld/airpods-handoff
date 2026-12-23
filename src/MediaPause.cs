// Pauses (never toggles) whatever is playing, using the same Windows media controls as the volume flyout.
// Called through raw vtables so the app needs no extra libraries. Slot numbers come from
// Windows.Media.Control metadata; slots 0-5 are IInspectable.
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AirPodsHandoff
{
    static class MediaPause
    {
        [DllImport("combase.dll")] static extern int RoInitialize(int type);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr cls, ref Guid iid, out IntPtr factory);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetPtr(IntPtr self, out IntPtr v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInt(IntPtr self, out int v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetByte(IntPtr self, out byte v);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetAt(IntPtr self, int i, out IntPtr v);

        static T Slot<T>(IntPtr o, int slot) where T : class
        {
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(o), slot * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn, typeof(T));
        }
        static IntPtr Ptr(IntPtr o, int slot)
        {
            IntPtr r; Marshal.ThrowExceptionForHR(Slot<GetPtr>(o, slot)(o, out r));
            if (r == IntPtr.Zero) throw new InvalidOperationException("empty result");
            return r;
        }
        static int Int(IntPtr o, int slot) { int r; Marshal.ThrowExceptionForHR(Slot<GetInt>(o, slot)(o, out r)); return r; }
        static void Free(IntPtr o) { if (o != IntPtr.Zero) Marshal.Release(o); }

        static void Wait(IntPtr op, int ms)
        {
            Guid iid = new Guid("00000036-0000-0000-c000-000000000046"); IntPtr info;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(op, ref iid, out info));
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

        public static int PauseAll()
        {
            RoInitialize(1);
            IntPtr name = IntPtr.Zero, factory = IntPtr.Zero, op = IntPtr.Zero, mgr = IntPtr.Zero, list = IntPtr.Zero;
            const string cls = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
            int paused = 0;
            try
            {
                Marshal.ThrowExceptionForHR(WindowsCreateString(cls, cls.Length, out name));
                Guid iid = new Guid("2050c4ee-11a0-57de-aed7-c97c70338245");
                Marshal.ThrowExceptionForHR(RoGetActivationFactory(name, ref iid, out factory));
                op = Ptr(factory, 6);            // RequestAsync
                Wait(op, 800);
                mgr = Ptr(op, 8);                // GetResults
                list = Ptr(mgr, 7);              // GetSessions
                int n = Int(list, 7);            // Size
                for (int i = 0; i < n; i++)
                {
                    IntPtr s = IntPtr.Zero, info = IntPtr.Zero, p = IntPtr.Zero;
                    try
                    {
                        Marshal.ThrowExceptionForHR(Slot<GetAt>(list, 6)(list, i, out s));
                        info = Ptr(s, 9);        // GetPlaybackInfo
                        if (Int(info, 7) != 4) continue;  // 4 = playing
                        p = Ptr(s, 11);          // TryPauseAsync
                        Wait(p, 400);
                        byte ok;
                        Marshal.ThrowExceptionForHR(Slot<GetByte>(p, 8)(p, out ok));
                        if (ok != 0) paused++;
                    }
                    catch (Exception e) { Log.Write("one player did not pause: " + e.Message); }
                    finally { Free(p); Free(info); Free(s); }
                }
                Log.Write("media sessions " + n + ", paused " + paused);
            }
            finally { Free(list); Free(mgr); Free(op); Free(factory); if (name != IntPtr.Zero) WindowsDeleteString(name); }
            return paused;
        }
    }
}
