using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Clipeo
{
    /// <summary>
    /// Captura el audio del PC (loopback) o el microfono a PCM 48 kHz estereo de 16 bits.
    /// El silencio no se guarda, y el AAC solo se codifica al guardar un clip.
    /// </summary>
    class AudioCapture
    {
        public const int Rate = 48000, Frame = 4;

        public class Chunk { public long Time; public byte[] Data; }

        readonly bool loopback;
        readonly string device; // id elegido, o "" para seguir al predeterminado
        readonly object sync = new object();
        readonly LinkedList<Chunk> chunks = new LinkedList<Chunk>();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        Thread thread;
        long bytes, loose;

        public int KeepSeconds = 60;
        public bool Keep = true;                 // false: solo para escuchar, no se guarda nada
        public volatile Action<byte[], int> Heard; // recibe todo lo capturado; null en los tramos de silencio
        public volatile string Problem;            // por que no se esta oyendo nada, o null
        public long Bytes { get { return bytes; } }
        public long Loose { get { return loose; } } // soltado desde el principio

        public AudioCapture(bool loopback, string device) { this.loopback = loopback; this.device = device; }

        public void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = loopback ? "audio-pc" : "audio-mic" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Stop()
        {
            stop.Set();
            if (thread != null) thread.Join(2000);
        }

        void Run()
        {
            // Si el dispositivo desaparece o cambia el predeterminado, se vuelve a abrir.
            while (!stop.WaitOne(0))
            {
                try { CaptureDevice(); }
                catch (Exception e) { Problem = Why(e); }
                if (stop.WaitOne(1000)) return;
            }
        }

        string Why(Exception e)
        {
            switch (Marshal.GetHRForException(e))
            {
                case unchecked((int)0x80070005): return L.T("Windows no le da permiso", "Windows is denying access");
                case unchecked((int)0x80070490): return loopback ? L.T("no hay ninguna salida conectada", "no output is connected") : L.T("no hay ninguno conectado", "none is connected");
                case unchecked((int)0x8889000A): return L.T("lo está usando solo otro programa", "another program has exclusive use of it");
            }
            return e is IOException ? L.T("está desconectado", "it is disconnected") : e.Message;
        }

        static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

        /// <summary>
        /// El dispositivo elegido si esta conectado. Si falta la salida de audio se usa la predeterminada hasta que vuelva;
        /// con el microfono no, para no grabar nunca uno que no se ha elegido.
        /// </summary>
        string Resolve(IMMDeviceEnumerator en, out IMMDevice dev)
        {
            string id;
            if (device != "")
            {
                int state;
                if (en.GetDevice(device, out dev) >= 0)
                {
                    if (dev.GetState(out state) >= 0 && state == 1) return device;
                    Marshal.ReleaseComObject(dev);
                }
                if (!loopback) throw new IOException(L.T("Micrófono desconectado", "Microphone disconnected"));
            }
            Check(en.GetDefaultAudioEndpoint(loopback ? 0 : 1, 0, out dev));
            Check(dev.GetId(out id));
            return id;
        }

        void CaptureDevice()
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDevice dev = null;
            IAudioClient client = null;
            IAudioCaptureClient cap = null;
            IntPtr fmt = Marshal.AllocHGlobal(18);
            try
            {
                string id = Resolve(en, out dev);
                Guid iid = typeof(IAudioClient).GUID;
                object o;
                Check(dev.Activate(ref iid, 23, IntPtr.Zero, out o));
                client = (IAudioClient)o;

                Marshal.WriteInt16(fmt, 0, 1);              // PCM
                Marshal.WriteInt16(fmt, 2, 2);              // estereo
                Marshal.WriteInt32(fmt, 4, Rate);
                Marshal.WriteInt32(fmt, 8, Rate * Frame);
                Marshal.WriteInt16(fmt, 12, Frame);
                Marshal.WriteInt16(fmt, 14, 16);
                Marshal.WriteInt16(fmt, 16, 0);
                // AUTOCONVERTPCM | SRC_DEFAULT_QUALITY, mas LOOPBACK para el audio del PC
                uint flags = 0x80000000 | 0x08000000 | (loopback ? 0x00020000u : 0);
                Check(client.Initialize(0, flags, Clock.Second, 0, fmt, IntPtr.Zero));
                iid = typeof(IAudioCaptureClient).GUID;
                Check(client.GetService(ref iid, out o));
                cap = (IAudioCaptureClient)o;
                Check(client.Start());
                Problem = null;

                var acc = new MemoryStream(65536);
                var tmp = new byte[65536];
                int polls = 0;
                // Despertar 10 veces por segundo en vez de 100: menos trabajo para la CPU.
                while (!stop.WaitOne(100))
                {
                    long accTime = 0;
                    uint next;
                    Check(cap.GetNextPacketSize(out next));
                    while (next > 0)
                    {
                        IntPtr data; uint frames, fl; ulong pos, qpc;
                        Check(cap.GetBuffer(out data, out frames, out fl, out pos, out qpc));
                        int n = (int)frames * Frame;
                        long t = (fl & 4) != 0 || qpc == 0 ? Clock.Now - frames * Clock.Second / Rate : (long)qpc;
                        bool sound = (fl & 2) == 0 && n > 0;
                        if (sound)
                        {
                            if (tmp.Length < n) tmp = new byte[n];
                            Marshal.Copy(data, tmp, 0, n);
                        }
                        var heard = Heard;
                        if (heard != null && n > 0) heard(sound ? tmp : null, n);
                        if (sound && Keep)
                        {
                            long expected = accTime + acc.Length / Frame * Clock.Second / Rate;
                            if (acc.Length > 0 && Math.Abs(t - expected) > Clock.Second / 100) Flush(acc, accTime);
                            if (acc.Length == 0) accTime = t;
                            acc.Write(tmp, 0, n);
                        }
                        Check(cap.ReleaseBuffer(frames));
                        Check(cap.GetNextPacketSize(out next));
                    }
                    Flush(acc, accTime);
                    Evict();

                    if (++polls % 30 == 0)
                    {
                        IMMDevice d2;
                        string id2 = Resolve(en, out d2);
                        Marshal.ReleaseComObject(d2);
                        if (id2 != id) return;
                    }
                }
                client.Stop();
            }
            finally
            {
                Marshal.FreeHGlobal(fmt);
                if (cap != null) Marshal.ReleaseComObject(cap);
                if (client != null) Marshal.ReleaseComObject(client);
                if (dev != null) Marshal.ReleaseComObject(dev);
                Marshal.ReleaseComObject(en);
            }
        }

        void Flush(MemoryStream acc, long time)
        {
            if (acc.Length == 0) return;
            var c = new Chunk { Time = time, Data = acc.ToArray() };
            acc.SetLength(0);
            lock (sync) { chunks.AddLast(c); bytes += c.Data.Length; }
        }

        void Evict()
        {
            long limit = Clock.Now - (KeepSeconds + 5) * Clock.Second;
            lock (sync)
                while (chunks.Count > 0 && chunks.First.Value.Time < limit)
                {
                    bytes -= chunks.First.Value.Data.Length;
                    loose += chunks.First.Value.Data.Length;
                    chunks.RemoveFirst();
                }
        }

        /// <summary>Lista de lo grabado, sin copiar los datos.</summary>
        public List<Chunk> Snapshot() { lock (sync) return new List<Chunk>(chunks); }

        /// <summary>Escribe PCM continuo de [from, to), rellenando con silencio los huecos.</summary>
        public static void WriteRange(List<Chunk> list, string path, long from, long to)
        {
            long total = (to - from) * Rate / Clock.Second, pos = 0;
            const int tolerance = Rate / 50; // 20 ms: por debajo se asume continuo, para no meter chasquidos
            using (var f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 18))
            {
                foreach (var c in list)
                {
                    long target = (c.Time - from) * Rate / Clock.Second;
                    int count = c.Data.Length / Frame, skip = 0;
                    if (target + count <= 0) continue;
                    if (target >= total || pos >= total) break;
                    if (target < pos - tolerance || (pos == 0 && target < 0)) skip = (int)Math.Min(count, pos - target);
                    else if (target > pos + tolerance) { Silence(f, target - pos); pos = target; }
                    int n = (int)Math.Min(count - skip, total - pos);
                    if (n <= 0) continue;
                    f.Write(c.Data, skip * Frame, n * Frame);
                    pos += n;
                }
                Silence(f, total - pos);
            }
        }

        static void Silence(Stream s, long frames)
        {
            var z = new byte[65536];
            for (long left = frames * Frame; left > 0; left -= z.Length)
                s.Write(z, 0, (int)Math.Min(left, z.Length));
        }
    }

    /// <summary>Salida de audio o microfono conectado, con el nombre que muestra Windows.</summary>
    class AudioDevice
    {
        public string Id, Name;

        public static List<AudioDevice> All(bool outputs)
        {
            var r = new List<AudioDevice>();
            var en = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            IMMDeviceCollection list;
            if (en.EnumAudioEndpoints(outputs ? 0 : 1, 1, out list) >= 0)
            {
                int n;
                list.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice d;
                    if (list.Item(i, out d) < 0) continue;
                    string id;
                    if (d.GetId(out id) >= 0) r.Add(new AudioDevice { Id = id, Name = FriendlyName(d) ?? L.T("Dispositivo ", "Device ") + (i + 1) });
                    Marshal.ReleaseComObject(d);
                }
                Marshal.ReleaseComObject(list);
            }
            Marshal.ReleaseComObject(en);
            return r;
        }

        static string FriendlyName(IMMDevice d)
        {
            IPropertyStore s;
            if (d.OpenPropertyStore(0, out s) < 0) return null;
            var key = new PropertyKey { Set = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Id = 14 };
            PropVariant v;
            string name = null;
            if (s.GetValue(ref key, out v) >= 0)
            {
                if (v.Type == 31) name = Marshal.PtrToStringUni(v.Pointer); // VT_LPWSTR
                PropVariantClear(ref v);
            }
            Marshal.ReleaseComObject(s);
            return name;
        }

        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);
    }

    struct PropertyKey { public Guid Set; public int Id; }
    [StructLayout(LayoutKind.Sequential)]
    struct PropVariant { public short Type, R1, R2, R3; public IntPtr Pointer, Extra; }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(); void GetAt();
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int n);
        [PreserveSig] int Item(int i, out IMMDevice dev);
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection list);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice dev);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice dev);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, IntPtr fmt, IntPtr session);
        void GetBufferSize(); void GetStreamLatency(); void GetCurrentPadding(); void IsFormatSupported();
        void GetMixFormat(); void GetDevicePeriod();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void Reset(); void SetEventHandle();
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong pos, out ulong qpc);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}
