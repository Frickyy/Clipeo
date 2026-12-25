using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace Clipeo
{
    /// <summary>Reloj comun para video y audio: QPC en unidades de 100 ns (igual que WASAPI).</summary>
    static class Clock
    {
        public const long Second = 10000000;
        public static long Now
        {
            get
            {
                long t = Stopwatch.GetTimestamp(), f = Stopwatch.Frequency;
                return f == Second ? t : (t / f) * Second + (t % f) * Second / f;
            }
        }
    }

    class MonitorInfo
    {
        public string Device;      // \\.\DISPLAY1; Windows puede cambiar el numero al apagar o encender una pantalla
        public string Id;          // la pantalla fisica
        public int Adapter;        // indice DXGI del adaptador
        public int Output;         // indice de salida dentro del adaptador
        public uint Vendor;
        public long Handle;        // HMONITOR
        public int Width, Height, Hz;

        public bool IsPrimary
        {
            get
            {
                foreach (var s in System.Windows.Forms.Screen.AllScreens)
                    if (s.DeviceName == Device) return s.Primary;
                return false;
            }
        }

        public static List<MonitorInfo> All()
        {
            var list = new List<MonitorInfo>();
            Guid iid = typeof(IDXGIFactory1).GUID;
            object o;
            if (Native.CreateDXGIFactory1(ref iid, out o) < 0) return list;
            var factory = (IDXGIFactory1)o;
            try
            {
                for (uint a = 0; ; a++)
                {
                    IDXGIAdapter adapter;
                    if (factory.EnumAdapters(a, out adapter) < 0) break;
                    DXGI_ADAPTER_DESC ad;
                    adapter.GetDesc(out ad);
                    for (uint i = 0; ; i++)
                    {
                        IDXGIOutput output;
                        if (adapter.EnumOutputs(i, out output) < 0) break;
                        DXGI_OUTPUT_DESC od;
                        output.GetDesc(out od);
                        Marshal.ReleaseComObject(output);
                        var m = new MonitorInfo
                        {
                            Device = od.DeviceName, Adapter = (int)a, Output = (int)i,
                            Vendor = ad.VendorId, Handle = od.Monitor.ToInt64(),
                            Width = od.Right - od.Left, Height = od.Bottom - od.Top
                        };
                        Native.ReadMode(m);
                        m.Id = Native.MonitorId(m.Device);
                        list.Add(m);
                    }
                    Marshal.ReleaseComObject(adapter);
                }
            }
            finally { Marshal.ReleaseComObject(factory); }
            return list;
        }

        /// <summary>Hay una NVIDIA, aunque ninguna pantalla cuelgue de ella.</summary>
        public static bool HasNvidia()
        {
            Guid iid = typeof(IDXGIFactory1).GUID;
            object o;
            if (Native.CreateDXGIFactory1(ref iid, out o) < 0) return false;
            var factory = (IDXGIFactory1)o;
            try
            {
                IDXGIAdapter adapter;
                for (uint a = 0; factory.EnumAdapters(a, out adapter) >= 0; a++)
                {
                    DXGI_ADAPTER_DESC ad;
                    adapter.GetDesc(out ad);
                    Marshal.ReleaseComObject(adapter);
                    if (ad.VendorId == 0x10DE) return true;
                }
                return false;
            }
            finally { Marshal.ReleaseComObject(factory); }
        }

        /// <summary>El monitor elegido o, si ya no esta conectado, el principal.</summary>
        public static MonitorInfo Find(string wanted)
        {
            var all = All();
            foreach (var m in all) if (m.Id == wanted || m.Device == wanted) return m;
            foreach (var m in all) if (m.IsPrimary) return m;
            return all.Count > 0 ? all[0] : null;
        }

        public bool SameAs(MonitorInfo o) { return Id == o.Id && Device == o.Device && Adapter == o.Adapter && Output == o.Output; }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DXGI_ADAPTER_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public IntPtr DedicatedVideo, DedicatedSystem, SharedSystem;
        public long Luid;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DXGI_OUTPUT_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public int Left, Top, Right, Bottom;
        public int Attached, Rotation;
        public IntPtr Monitor;
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIFactory1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int EnumAdapters(uint i, out IDXGIAdapter adapter);
    }

    [ComImport, Guid("2411e7e1-12ac-4ccf-bd14-9798e8534dc0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIAdapter
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int EnumOutputs(uint i, out IDXGIOutput output);
        [PreserveSig] int GetDesc(out DXGI_ADAPTER_DESC desc);
    }

    [ComImport, Guid("ae02eedb-c735-4690-8d52-5a8dc20213aa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIOutput
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        [PreserveSig] int GetDesc(out DXGI_OUTPUT_DESC desc);
    }

    static class Native
    {
        [DllImport("dxgi.dll")]
        public static extern int CreateDXGIFactory1(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplaySettingsW(string device, int mode, IntPtr devmode);

        /// <summary>Resolucion fisica real, sin el escalado de DPI de Windows.</summary>
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevicesW(string device, uint i, IntPtr info, uint flags);

        /// <summary>Identificador fijo de la pantalla conectada a esa salida; si no se sabe, el nombre de la salida.</summary>
        public static string MonitorId(string device)
        {
            const int size = 840; // DISPLAY_DEVICEW
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                for (int i = 0; i < size; i += 4) Marshal.WriteInt32(p, i, 0);
                Marshal.WriteInt32(p, size);
                string id = EnumDisplayDevicesW(device, 0, p, 1) ? Marshal.PtrToStringUni(IntPtr.Add(p, 328)) : "";
                return string.IsNullOrEmpty(id) ? device : id;
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        public static void ReadMode(MonitorInfo m)
        {
            IntPtr p = Marshal.AllocHGlobal(512);
            try
            {
                for (int i = 0; i < 512; i += 4) Marshal.WriteInt32(p, i, 0);
                Marshal.WriteInt16(p, 68, 220); // dmSize
                if (!EnumDisplaySettingsW(m.Device, -1, p)) return;
                m.Width = Marshal.ReadInt32(p, 172);
                m.Height = Marshal.ReadInt32(p, 176);
                m.Hz = Marshal.ReadInt32(p, 184);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")]
        public static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr h);
        [DllImport("dwmapi.dll")]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h, int i);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        struct RECT { public int L, T, R, B; }

        /// <summary>La ventana cubre un monitor entero (pantalla completa o sin bordes).</summary>
        public static bool IsFullscreen(IntPtr h)
        {
            RECT r;
            if (!GetWindowRect(h, out r)) return false;
            // Una ventana normal maximizada tambien lo cubre si la barra de tareas se oculta sola.
            if (IsZoomed(h) && (GetWindowLongW(h, -16) & 0xC00000) == 0xC00000) return false;
            var sb = new StringBuilder(64);
            GetClassNameW(h, sb, 64);
            string c = sb.ToString();
            if (c == "Progman" || c == "WorkerW" || c.StartsWith("XamlExplorer") || c.StartsWith("Windows.UI.Core")) return false;
            var b = System.Windows.Forms.Screen.FromHandle(h).Bounds;
            return r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom;
        }

        // ---- Job object: si Clipeo se cierra o falla, Windows mata tambien a ffmpeg ----
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr a, string n);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int cls, IntPtr info, int len);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
        static IntPtr job;

        public static void KillWithParent(Process p)
        {
            if (job == IntPtr.Zero)
            {
                job = CreateJobObjectW(IntPtr.Zero, null);
                IntPtr info = Marshal.AllocHGlobal(144); // JOBOBJECT_EXTENDED_LIMIT_INFORMATION (x64)
                for (int i = 0; i < 144; i += 4) Marshal.WriteInt32(info, i, 0);
                Marshal.WriteInt32(info, 16, 0x2000); // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                SetInformationJobObject(job, 9, info, 144);
                Marshal.FreeHGlobal(info);
            }
            try { AssignProcessToJobObject(job, p.Handle); } catch { }
        }
    }
}
