using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Runtime;
using System.Text;
using System.Threading;

namespace Clipeo
{
    static class Ffmpeg
    {
        static string path;

        public static string Path
        {
            get
            {
                if (path != null && File.Exists(path)) return path;
                var dirs = new List<string> { System.Windows.Forms.Application.StartupPath };
                dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'));
                // Recien instalado, su carpeta ya esta en el PATH de Windows, pero no en el de los programas que estaban abiertos.
                foreach (var where in new[] { EnvironmentVariableTarget.User, EnvironmentVariableTarget.Machine })
                    try { dirs.AddRange((Environment.GetEnvironmentVariable("PATH", where) ?? "").Split(';')); }
                    catch (System.Security.SecurityException) { }
                foreach (string d in dirs)
                {
                    try
                    {
                        string f = System.IO.Path.Combine(d.Trim().Trim('"'), "ffmpeg.exe");
                        // Una entrada relativa del PATH buscaria en la carpeta actual: ahi podria haber un programa falso.
                        if (System.IO.Path.IsPathRooted(f) && File.Exists(f)) return path = f;
                    }
                    catch (ArgumentException) { }
                }
                return null;
            }
        }

        public static Process Start(string args, bool output = false)
        {
            if (Path == null) throw new FileNotFoundException(L.T("No encuentro ffmpeg.exe", "ffmpeg.exe not found"));
            var p = new Process();
            p.StartInfo = new ProcessStartInfo(Path, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardInput = true,
                RedirectStandardOutput = output
            };
            p.Start();
            Native.KillWithParent(p);
            return p;
        }
    }

    /// <summary>Mantiene ffmpeg capturando y llena los buferes. Se recupera solo si la captura se corta.</summary>
    class Recorder
    {
        readonly Config cfg;
        readonly VideoBuffer video = new VideoBuffer();
        readonly AudioCapture pc, mic;
        AudioCapture ear; // microfono abierto solo para la voz, cuando no se graba
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        Thread thread;
        Process proc;
        readonly object procLock = new object();
        bool wgcOnly;
        volatile bool quiet;      // ddagrab no arranca porque la pantalla esta quieta: mientras tanto, gfxcapture
        volatile bool woke;       // la pantalla acaba de moverse: si ahora ddagrab no arranca, no es por eso
        volatile bool moved;      // la pantalla elegida ya no es la que se estaba grabando
        uint vendor;              // fabricante de la grafica en uso
        bool nvidia;              // la pantalla no cuelga de una NVIDIA, pero hay una (notebooks con dos graficas)
        int plan;                 // quien codifica: 0 = la grafica, 1 = igual, pero el procesador convierte la imagen (AMD), 2 = el procesador
        bool encoderOk;           // con ese plan ya se ha grabado: los cortes posteriores no son culpa suya
        string encoderError;      // por que se dejo de usar la grafica
        long cpuSince;            // desde cuando codifica el procesador; 0 si no tiene sentido volver a probar la grafica

        public volatile bool Running;        // esta llegando video
        public volatile string Error;        // en palabras simples
        public volatile string CpuReason;    // por que codifica el procesador, que gasta mas; null si lo hace la grafica

        public Recorder(Config c)
        {
            cfg = c;
            if (c.PcAudio) pc = new AudioCapture(true, c.PcDevice);
            if (c.Mic) mic = new AudioCapture(false, c.MicDevice);
            SetSeconds(c.Seconds);
        }

        public void SetSeconds(int s)
        {
            video.KeepSeconds = s;
            if (pc != null) pc.KeepSeconds = s;
            if (mic != null) mic.KeepSeconds = s;
        }

        /// <summary>Lo que se pidio grabar y no esta sonando, o null. El video sigue igual.</summary>
        public string SoundProblem
        {
            get
            {
                if (mic != null && mic.Problem != null) return L.T("Sin micrófono: ", "No microphone: ") + mic.Problem;
                return pc != null && pc.Problem != null ? L.T("Sin audio del PC: ", "No PC audio: ") + pc.Problem : null;
            }
        }

        public double BufferedSeconds { get { return video.BufferedSeconds; } }
        public bool Has(long from) { return video.Has(from); }
        public long Bytes { get { return video.Bytes + (pc == null ? 0 : pc.Bytes) + (mic == null ? 0 : mic.Bytes); } }

        long cleaned, most; // de lo soltado, lo ya limpiado; y lo maximo que estuvo en uso

        /// <summary>
        /// Con RAM de sobra, .NET puede tardar mas de una hora en devolver lo que el bufer va soltando: unos 40 MB por minuto,
        /// y cientos de golpe al cerrar CS2. Se limpia al llegar a la cuarta parte de lo que esta en uso.
        /// </summary>
        void Clean()
        {
            long used = Bytes, loose = video.Loose + (pc == null ? 0 : pc.Loose) + (mic == null ? 0 : mic.Loose) - cleaned;
            most = Math.Max(most, used);
            if (loose < Math.Max(25000000, used / 4) || video.InUse) return;
            cleaned += loose;
            if (used < most / 2)
            {
                // Lo que queda esta salpicado entre lo libre: sin juntarlo, el espacio no vuelve a Windows. Lo hace en dos vueltas.
                most = used;
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect();
            }
            GC.Collect();
        }

        public void Start()
        {
            if (pc != null) pc.Start();
            if (mic != null) mic.Start();
            thread = new Thread(Run) { IsBackground = true, Name = "video" };
            thread.Start();
        }

        /// <summary>Pasa a "heard" lo que oye el microfono elegido, se grabe o no. Con null deja de escuchar.</summary>
        public void Listen(Action<byte[], int> heard)
        {
            if (mic != null) { mic.Heard = heard; return; }
            if (heard == null) { if (ear != null) { ear.Heard = null; ear.Stop(); ear = null; } return; }
            if (ear != null) { ear.Heard = heard; return; }
            ear = new AudioCapture(false, cfg.MicDevice) { Keep = false, Heard = heard };
            ear.Start();
        }

        public void Stop()
        {
            stop.Set();
            Listen(null);
            Kill();
            if (thread != null) thread.Join(3000);
            if (pc != null) pc.Stop();
            if (mic != null) mic.Stop();
            video.Clear();
        }

        void Kill()
        {
            lock (procLock)
                if (proc != null) try { proc.Kill(); } catch { }
        }

        public static string NoScreen { get { return L.T("No hay ningún monitor disponible", "No display available"); } }

        void Run()
        {
            int fails = 0;
            while (!stop.WaitOne(0))
            {
                var sw = Stopwatch.StartNew();
                string err = null;
                try { err = CaptureOnce(); }
                catch (Exception e) { err = e.Message; }
                bool hadVideo = Running;
                Running = false;
                if (stop.WaitOne(0)) return;
                if (err == NoScreen)
                {
                    // Pantalla apagada: no fallo ni la captura ni el codificador, asi que no hay nada que cambiar.
                    Error = err; fails = 0; quiet = false;
                    RetryEncoder(0);
                    if (stop.WaitOne(2000)) return;
                    continue;
                }

                // Cortes normales: cambio de modo de pantalla, juego que entra en pantalla completa...
                if (sw.ElapsedMilliseconds > 5000 || moved) fails = 0; else fails++;
                if (hadVideo && fails == 0 && !moved) encoderOk = true;
                if (fails == 0) RetryEncoder(1800 * Clock.Second);
                if (fails >= 2)
                {
                    Error = string.IsNullOrEmpty(err) ? L.T("La captura se ha detenido", "Capture stopped") : Simple(err);
                    quiet = false;
                    bool capture = err != null && (err.Contains("ddagrab") || err.Contains("gfxcapture"));
                    bool encoder = err != null && (err.Contains("_nvenc") || err.Contains("_amf"));
                    // Si ffmpeg senala al codificador, cambiar de metodo de captura no arregla nada.
                    if (!encoder || encoderOk) wgcOnly = !wgcOnly;
                    bool unsure = vendor == 0x1002 && !wgcOnly && !capture; // AMD: ante un error que no dice de donde viene, se prueba todo
                    if (!encoderOk && (encoder || unsure))
                    {
                        plan = plan == 0 && vendor != 0x1002 ? 2 : (plan + 1) % 3;
                        bool old = err != null && err.Contains("Driver does not support");
                        cpuSince = plan == 2 && !old ? Clock.Now : 0;
                        encoderError = old ? L.T("el ffmpeg instalado pide un controlador de NVIDIA más nuevo.", "the installed ffmpeg needs a newer NVIDIA driver.")
                            : string.IsNullOrEmpty(err) ? Error : err.Substring(err.IndexOf("] ") + 1).Trim(); // sin el "[h264_nvenc @ 0000...]"
                    }
                }
                if (stop.WaitOne(Math.Min(10000, 200 + fails * 1000))) return;
            }
        }

        /// <summary>Los errores de ffmpeg que se arreglan cambiandolo por otro; el resto queda como viene.</summary>
        static string Simple(string err)
        {
            foreach (string s in new[] { "No such filter", "Unrecognized option", "Option not found", "Unknown encoder" })
                if (err.Contains(s)) return L.T("Necesita ffmpeg 8.1 o más nuevo", "Needs ffmpeg 8.1 or newer");
            return err;
        }

        /// <summary>El fallo pudo ser pasajero: se prueba otra vez la grafica, solo en un corte que ya ocurrio y no muy seguido.</summary>
        void RetryEncoder(long after)
        {
            if (plan != 2 || cpuSince == 0 || Clock.Now - cpuSince < after) return;
            plan = 0; encoderOk = false;
        }

        string BuildArgs(MonitorInfo m, string pipe, out string key)
        {
            int w = m.Width, h = m.Height;
            bool scale = Fit(cfg, ref w, ref h);
            string cursor = cfg.Cursor ? "1" : "0";

            // Nativa: Desktop Duplication (lo mas barato). Reducida: Windows Graphics Capture, que escala en la GPU.
            bool dda = !scale && !wgcOnly && !quiet;
            string filter = dda
                ? "ddagrab=output_idx=" + m.Output + ":framerate=" + cfg.Fps + ":draw_mouse=" + cursor
                : "gfxcapture=hmonitor=" + m.Handle + ":max_framerate=" + cfg.Fps + ":capture_cursor=" + cursor
                  + ":width=" + w + ":height=" + h + ":resize_mode=scale_aspect:scale_mode=bicubic";
            // gfxcapture solo entrega cuando la pantalla cambia. Se completan los FPS a la salida, y no con el filtro "fps", que
            // retiene cada imagen hasta que llega la siguiente: con la pantalla quieta no se grababa nada.
            string rate = dda ? "" : " -fps_mode cfr -r " + cfg.Fps;

            if (m.Vendor != vendor)
            {
                vendor = m.Vendor; plan = 0; encoderOk = false; // otra grafica: se empieza de nuevo
                nvidia = vendor != 0x10DE && vendor != 0x1002 && MonitorInfo.HasNvidia();
            }
            string codec = cfg.Codec, enc, cpu = null;
            if ((m.Vendor == 0x10DE || nvidia) && plan < 2)
            {
                // Entre dos graficas la imagen solo puede pasar por la RAM: gasta un tercio de nucleo, contra mas de uno de codificar ahi.
                if (nvidia) filter += ",hwdownload,format=bgra";
                enc = cfg.Codec + "_nvenc -preset p4 -tune hq -rc vbr -delay 0";
            }
            else if (m.Vendor == 0x1002 && plan < 2)
            {
                // El codificador de AMD no admite la imagen BGRA de la pantalla (SubmitInput, error 18): hay que pasarla a NV12.
                filter += plan == 0
                    ? ",vpp_amf=format=nv12:color_profile=bt709:in_color_range=full:out_color_range=studio"
                      + ":in_trc=bt709:out_trc=bt709:in_primaries=bt709:out_primaries=bt709"
                    : ",hwdownload,format=bgra,scale=out_color_matrix=bt709:out_range=tv,format=nv12";
                enc = cfg.Codec + "_amf -usage transcoding -quality balanced -rc vbr_peak";
            }
            else
            {
                // Sin decir la matriz, ffmpeg usa BT.601 y no lo anota: los reproductores suponen BT.709 y los colores salen corridos.
                filter += ",hwdownload,format=bgra,scale=out_color_matrix=bt709:out_range=tv,format=yuv420p";
                // Sin "zerolatency" entrega la imagen 200 a 450 ms tarde, y como se anota al llegar, el sonido quedaria adelantado.
                // Siempre H.264: HEVC en el procesador gasta 5 nucleos.
                codec = "h264";
                enc = "libx264 -preset ultrafast -tune zerolatency";
                cpu = plan == 2 ? L.T("La placa de video no pudo codificar: ", "The graphics card could not encode: ") + encoderError
                    : L.T("Clipeo solo codifica con placas de video NVIDIA o AMD, y esta pantalla usa otra.", "Clipeo only encodes on NVIDIA or AMD graphics cards, and this display uses another one.");
            }
            CpuReason = cpu;

            key = codec + " " + w + "x" + h + "@" + cfg.Fps + " " + m.Id; // no mezclar dos pantallas en un clip
            return "-hide_banner -loglevel error -nostdin -init_hw_device d3d11va=gpu:" + m.Adapter + " -filter_hw_device gpu"
                + " -filter_complex \"" + filter + "[v]\" -map \"[v]\" -c:v " + enc
                + " -b:v " + cfg.Mbps + "M -maxrate " + cfg.Mbps * 1500 + "k -bufsize " + cfg.Mbps * 2 + "M"
                + rate + " -g " + cfg.Fps + " -bf 0 -muxdelay 0 -muxpreload 0 -flush_packets 1"
                + " -mpegts_start_pid 0x100 -mpegts_pmt_start_pid 0x1000 -f mpegts -y \\\\.\\pipe\\" + pipe;
        }

        string CaptureOnce()
        {
            var m = MonitorInfo.Find(cfg.Monitor);
            if (m == null) return NoScreen;
            moved = false;
            string name = "clipeo-" + Guid.NewGuid().ToString("N"), key;
            string args = BuildArgs(m, name, out key);
            using (var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, 1 << 20, 0))
            {
                var log = new StringBuilder();
                Process p;
                lock (procLock)
                {
                    if (stop.WaitOne(0)) return null;
                    p = proc = Ffmpeg.Start(args);
                }
                bool still = false;                     // se corta porque la pantalla estuvo quieta hasta ahora
                bool steady = args.Contains("ddagrab"); // una vez que arranca manda siempre; gfxcapture calla mientras la pantalla esta quieta
                long joined = 0, got = 0, seen = 0;     // hora en que se conecto, de los ultimos datos y de los que habia en la vuelta anterior
                int silent = 0;
                // Si la pantalla elegida se apaga, se graba otra: hay que volver a la elegida en cuanto reaparezca.
                var watch = new Timer(delegate
                {
                    try
                    {
                        // Con la pantalla quieta o apagada ddagrab no arranca, y hasta que algo cambie gasta un nucleo entero (FFmpeg 8 a 9.1).
                        long last = Interlocked.Read(ref got), since = Interlocked.Read(ref joined);
                        if (steady && last == 0 && since != 0 && Clock.Now - since > 2 * Clock.Second)
                        {
                            lock (procLock) if (proc == p) { if (woke) wgcOnly = true; else quiet = true; moved = true; p.Kill(); }
                            return;
                        }
                        // ffmpeg colgado, 12 segundos sin mandar nada: sin esto se seguiria diciendo que graba.
                        silent = steady && last != 0 && last == seen ? silent + 1 : 0;
                        seen = last;
                        if (silent == 4) lock (procLock) if (proc == p) { p.Kill(); return; }

                        var now = MonitorInfo.Find(cfg.Monitor);
                        if (now == null || now.SameAs(m)) return;
                        lock (procLock) if (proc == p) { moved = true; p.Kill(); }
                    }
                    catch (Exception) { } // a mitad de un cambio de pantallas; se mira otra vez en la proxima vuelta
                }, null, 3000, 3000);
                try
                {
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null && log.Length < 2000) lock (log) log.AppendLine(e.Data); };
                    p.BeginErrorReadLine();
                    try { p.PriorityClass = ProcessPriorityClass.AboveNormal; } catch { }

                    var ar = pipe.BeginWaitForConnection(null, null);
                    while (!ar.AsyncWaitHandle.WaitOne(200))
                        if (p.HasExited) { lock (log) return FirstLine(log.ToString()); }
                    pipe.EndWaitForConnection(ar);

                    video.BeginSession(key);
                    var buf = new byte[1 << 18];
                    int n;
                    long first = 0;
                    Interlocked.Exchange(ref joined, Clock.Now);
                    while ((n = pipe.Read(buf, 0, buf.Length)) > 0)
                    {
                        long now = Clock.Now;
                        // Tras una quietud larga, ffmpeg fabrica de golpe las imagenes que faltaron (una hora son 216.000), y hasta
                        // terminar no llega lo de ahora: es mejor empezar de nuevo.
                        if (!steady && got != 0 && now - got > 10 * Clock.Second) { still = true; return null; }
                        // La PC estuvo suspendida: lo de antes y lo de ahora quedarian en el mismo grupo de imagenes, con el hueco adentro,
                        // y el clip mostraria solo lo de antes.
                        if (steady && got != 0 && now - got > 5 * Clock.Second) { moved = true; return null; }
                        if (first == 0) { first = now; if (steady) woke = false; }
                        if (quiet && now - first > 5 * Clock.Second) { quiet = false; woke = true; return null; } // se mueve de verdad: vuelve ddagrab
                        Interlocked.Exchange(ref got, now);
                        video.Feed(buf, n, now);
                        if (!Running) { Running = true; Error = null; }
                        Clean();
                    }
                    lock (log) return FirstLine(log.ToString());
                }
                finally
                {
                    watch.Dispose();
                    video.EndSession(still);
                    lock (procLock)
                    {
                        try { if (!p.HasExited) p.Kill(); } catch { }
                        proc = null;
                        p.Dispose();
                    }
                }
            }
        }

        static string FirstLine(string s)
        {
            s = s.Trim();
            int i = s.IndexOf('\n');
            return i < 0 ? s : s.Substring(0, i).Trim();
        }

        /// <summary>
        /// Pasa el tamano de la pantalla al que se va a grabar. Devuelve true si hay que achicar: porque se eligio una resolucion
        /// menor, o porque las placas no codifican H.264 de mas de 4096 pixeles de lado (HEVC llega a 8192).
        /// </summary>
        public static bool Fit(Config c, ref int w, ref int h)
        {
            double k = Math.Min(c.Height > 0 ? c.Height / (double)h : 1, (c.Codec == "hevc" ? 8192.0 : 4096.0) / Math.Max(w, h));
            if (k >= 1) { w &= ~1; h &= ~1; return false; }
            w = (int)Math.Round(w * k / 2) * 2; h = (int)Math.Round(h * k) & ~1;
            return true;
        }

        /// <summary>Rivales que quedaban cuando el jugador se quedo solo en esa ronda, o 0 si no paso.</summary>
        public int FindClutch(long from, long to, bool ct, out long start)
        {
            start = 0;
            var gops = video.Snapshot(from, to);
            try
            {
                gops.RemoveAll(g => g.Wall < from);
                // Casi siempre basta con mirar el final: si quedaban companeros vivos, no hay nada que buscar.
                var last = AliveReader.Read(gops.GetRange(Math.Max(0, gops.Count - 5), Math.Min(5, gops.Count)));
                for (int i = last.Count - 1; i >= 0; i--)
                {
                    int mine = ct ? last[i].Ct : last[i].T;
                    if (mine > 1) return 0;
                    if (mine >= 0) break;
                }
                return AliveReader.FindClutch(AliveReader.Read(gops), ct, out start);
            }
            finally { video.Release(); }
        }

        readonly object saveLock = new object();

        /// <summary>
        /// Guarda el tramo [from, end]. Devuelve la ruta del .mp4. Si en la carpeta no se puede escribir, lo guarda en la de fabrica
        /// y avisa por que a "moved".
        /// </summary>
        public string SaveClip(long from, long end, string label, string folder, Config c, Action copied = null, Action<string> moved = null)
        {
            Thread.Sleep(300); // dejar que lleguen los fotogramas y el audio del instante de la pulsacion
            string tmp = null;
            end = Math.Min(end, Clock.Now); // al cerrar Clipeo puede no haber llegado el margen final
            var gops = video.Snapshot(from, end);
            var sound = new List<KeyValuePair<AudioCapture, List<AudioCapture.Chunk>>>();
            foreach (var a in new[] { pc, mic }) if (a != null) sound.Add(new KeyValuePair<AudioCapture, List<AudioCapture.Chunk>>(a, a.Snapshot()));
            if (copied != null) copied(); // desde aqui ya no importa que se vacie el bufer
            Monitor.Enter(saveLock); // los clips que coincidan se guardan de uno en uno
            try
            {
                if (gops.Count == 0) throw new InvalidOperationException(L.T("No hay nada grabado de ese momento", "Nothing was recorded at that moment"));
                long size = (end - from) / Clock.Second * AudioCapture.Rate * AudioCapture.Frame * sound.Count;
                foreach (var g in gops) size += g.Length;
                tmp = Disk.TempFolder(size, c.Folder);
                // Una pantalla quieta puede llevar asi mucho mas de lo pedido: se cuenta desde lo pedido.
                long start = gops[0].Wall < from - 12 * Clock.Second ? from - Clock.Second : gops[0].Wall;

                // Un .ts por sesion; "duration" conserva los huecos si la captura se reinicio por el medio.
                var list = new StringBuilder("ffconcat version 1.0\n");
                for (int i = 0, part = 0; i < gops.Count; part++)
                {
                    Session s = gops[i].S;
                    long partStart = part == 0 ? start : gops[i].Wall;
                    string file = "p" + part + ".ts";
                    using (var f = new FileStream(Path.Combine(tmp, file), FileMode.Create, FileAccess.Write, FileShare.None, 1 << 18))
                    {
                        f.Write(s.Pat, 0, 188);
                        f.Write(s.Pmt, 0, 188);
                        for (; i < gops.Count && gops[i].S == s; i++) VideoBuffer.Write(gops[i], f);
                        // De una captura cortada enseguida quedan pocos paquetes, y ffmpeg no reconoce un .ts tan corto: falla el clip entero.
                        for (int k = 0; k < 20; k++) f.Write(VideoBuffer.EmptyPacket, 0, 188);
                    }
                    list.Append("file '" + file + "'\n");
                    if (i < gops.Count) list.Append("duration " + Sec(gops[i].Wall - partStart) + "\n");
                }
                string listPath = Path.Combine(tmp, "lista.txt");
                File.WriteAllText(listPath, list.ToString(), new UTF8Encoding(false));

                string inputs = " -f concat -safe 0 -i " + Q(listPath), maps = " -map 0:v";
                int audios = 0;
                bool louder = false;
                string filter = "", mixed = "";
                foreach (var a in sound)
                {
                    int volume = a.Key == pc ? c.PcVolume : c.MicVolume; // se aplica al guardar: vale tambien para lo ya grabado
                    louder |= volume > 100;
                    string raw = Path.Combine(tmp, "a" + audios + ".raw");
                    AudioCapture.WriteRange(a.Value, raw, start, end);
                    inputs += " -f s16le -ar 48000 -ac 2 -i " + Q(raw);
                    audios++;
                    filter += "[" + audios + ":a]volume=" + (volume / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "[v" + audios + "];";
                    mixed += "[v" + audios + "]";
                }
                if (audios > 0)
                {
                    // El limitador evita que la suma, o un volumen por encima de 100, sature.
                    filter += mixed + (audios == 2 ? "amix=inputs=2:duration=longest:normalize=0," : "")
                        + (audios == 2 || louder ? "alimiter=limit=0.97:level=0" : "anull") + "[a]";
                    maps = " -filter_complex \"" + filter + "\"" + maps + " -map \"[a]\" -c:a aac -b:a " + c.AudioKbps + "k";
                }

                string name = label + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                string args = "-hide_banner -loglevel error -nostdin -n" + inputs + maps + " -c:v copy"
                    + (gops[0].S.Key.StartsWith("hevc") ? " -tag:v hvc1" : "")
                    + " -t " + Sec(end - start) + " -movflags +faststart ";
                try { return Write(args, folder, name, size); }
                catch (DiskException e)
                {
                    // Ese momento no se puede volver a grabar: mejor en otra carpeta que perderlo.
                    string spare = Config.DefaultFolder, output = null;
                    if (folder.StartsWith(c.Folder, StringComparison.OrdinalIgnoreCase))
                        spare = Path.Combine(spare, folder.Substring(c.Folder.Length).TrimStart('\\')); // con su juego y su jugada
                    if (!spare.Equals(folder, StringComparison.OrdinalIgnoreCase))
                        try { output = Write(args, spare, name, size); } catch (Exception) { }
                    if (output == null) throw;
                    if (moved != null) moved(e.Message);
                    return output;
                }
            }
            finally
            {
                Monitor.Exit(saveLock);
                video.Release();
                try { if (tmp != null && Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
            }
        }

        static string Write(string args, string folder, string name, long size)
        {
            Disk.Prepare(folder, size);
            string output = Path.Combine(folder, name + ".mp4");
            for (int k = 2; File.Exists(output); k++) output = Path.Combine(folder, name + " (" + k + ").mp4");
            using (var p = Ffmpeg.Start(args + Q(output)))
            {
                string err = p.StandardError.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode == 0) return output;
                try { File.Delete(output); } catch { }
                string why = Disk.Explain(err, folder);
                if (why != null) throw new DiskException(why);
                throw new IOException("ffmpeg: " + FirstLine(err));
            }
        }

        static string Q(string s) { return "\"" + s + "\""; }
        static string Sec(long t) { return (t / (double)Clock.Second).ToString("0.000000", CultureInfo.InvariantCulture); }
    }
}
