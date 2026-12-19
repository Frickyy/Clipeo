using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Clipeo
{
    /// <summary>
    /// CS2 no informa a otros programas de cuantos jugadores quedan vivos mientras se juega, pero lo dibuja arriba
    /// en pantalla. Aqui se lee de los fotogramas clave (uno por segundo) que ya estan en el bufer.
    /// </summary>
    static class AliveReader
    {
        public class Sample { public long Time; public int Ct, T; }

        public const int W = 90, H = 20;        // recorte alrededor de los dos numeros, con la imagen a 1080 de alto
        const int DW = 13, DH = 12, DY = 5;
        const int CtX = 15, TX = 73;            // CT siempre a la izquierda
        const double MinScore = 0.75, MinGap = 0.05;

        // Forma media de los numeros 0 a 5 (13x12, un digito hexadecimal por punto).
        static readonly string[] Shapes =
        {
            "27deeeeec632239fecacee96324aec737bea62149ec737bea52149ec737cea52149ec737bea52149ec736bea51149fdb8ade952137deedefd7321159abcbb8321111111111111111111111111111",
            "46bdeea82011157ceeeb82111123577ca82011111247ca82010011257ca82111111257ca82111111257ca82111111257ca83111112258ca831221112469862111122222222222222222222222222",
            "27ceeeeda411159ddbaced511048b9539ed5111112235bed51111369cdeda411137cedc964211149dc9532111115aeda777631116aeeedddc511148bbbbbba411122212222111112222222222222",
            "26ceeeeea51105aedbacfe811038b9528fe70000126a9cfe70001239eeffd7111012599cfe71013687538ef81005adc97bff811148deedefc7111149bbbba7411111111111111112221112222221",
            "01127ded931101137cffd93111025cfffd9311005ceeced930006bedbaed94221aefeddeeda621aefeeeffed82068889ceec8521111149dd94111111137aa7211111111111111111121111111121",
            "49efeeeec511149eeca999411149ed82111000049eecbba7301049efeefed511148dda7bde72112598538de831136aa87bee732137deedeec6211149abbba8311111111111111111112222221111",
        };
        static readonly double[][] templates = Array.ConvertAll(Shapes, s =>
        {
            var d = new double[DW * DH];
            for (int i = 0; i < d.Length; i++) d[i] = Convert.ToInt32(s.Substring(i, 1), 16);
            Normalize(d);
            return d;
        });

        /// <summary>Resta la media y deja norma 1, para que el brillo del fondo no influya.</summary>
        static bool Normalize(double[] d)
        {
            double m = 0, n = 0;
            foreach (double v in d) m += v;
            m /= d.Length;
            for (int i = 0; i < d.Length; i++) { d[i] -= m; n += d[i] * d[i]; }
            n = Math.Sqrt(n);
            if (n < 20) return false; // sin contraste no hay numero
            for (int i = 0; i < d.Length; i++) d[i] /= n;
            return true;
        }

        /// <summary>Numero de vivos, o -1 si no se lee con claridad.</summary>
        public static int Digit(byte[] img, int offset, bool ct)
        {
            var best = new double[templates.Length];
            var d = new double[DW * DH];
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int y = 0; y < DH; y++)
                        for (int x = 0; x < DW; x++)
                            d[y * DW + x] = img[offset + (DY + dy + y) * W + (ct ? CtX : TX) + dx + x];
                    if (!Normalize(d)) continue;
                    for (int t = 0; t < templates.Length; t++)
                    {
                        double s = 0;
                        for (int i = 0; i < d.Length; i++) s += d[i] * templates[t][i];
                        if (s > best[t]) best[t] = s;
                    }
                }
            int b = 0;
            for (int t = 1; t < best.Length; t++) if (best[t] > best[b]) b = t;
            double second = 0;
            for (int t = 0; t < best.Length; t++) if (t != b) second = Math.Max(second, best[t]);
            return best[b] >= MinScore && best[b] - second >= MinGap ? b : -1;
        }

        public const string Filter = "scale=-2:1080,crop=90:20:(iw-90)/2:73,format=gray";

        /// <summary>Descodifica solo el fotograma clave de cada grupo.</summary>
        public static List<Sample> Read(List<Gop> gops)
        {
            var r = new List<Sample>();
            for (int i = 0; i < gops.Count; )
            {
                Session s = gops[i].S;
                var part = new List<Gop>();
                for (; i < gops.Count && gops[i].S == s; i++) if (gops[i].KeyLength > 0) part.Add(gops[i]);
                if (part.Count == 0) continue;
                byte[] img = Decode(s, part);
                if (img.Length != part.Count * W * H) continue; // no se sabria de que segundo es cada imagen
                for (int k = 0; k < part.Count; k++)
                    r.Add(new Sample { Time = part[k].Wall, Ct = Digit(img, k * W * H, true), T = Digit(img, k * W * H, false) });
            }
            return r;
        }

        static byte[] Decode(Session s, List<Gop> part)
        {
            using (var p = Ffmpeg.Start("-hide_banner -loglevel quiet -threads 2 -skip_frame nokey -f mpegts -i pipe:0 -an -vf \"" + Filter
                + "\" -fps_mode passthrough -f rawvideo pipe:1", true))
            {
                try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                p.ErrorDataReceived += delegate { };
                p.BeginErrorReadLine();
                var feeder = new Thread(delegate()
                {
                    try
                    {
                        using (var w = p.StandardInput.BaseStream)
                        {
                            w.Write(s.Pat, 0, 188);
                            w.Write(s.Pmt, 0, 188);
                            foreach (var g in part) VideoBuffer.Write(g, w, g.KeyLength);
                        }
                    }
                    catch (Exception) { }
                }) { IsBackground = true };
                feeder.Start();
                var o = new System.IO.MemoryStream();
                p.StandardOutput.BaseStream.CopyTo(o);
                feeder.Join();
                p.WaitForExit();
                return o.ToArray();
            }
        }

        /// <summary>
        /// Busca en una ronda ganada el momento en que el jugador se quedo solo. Devuelve cuantos rivales quedaban, o 0.
        /// </summary>
        public static int FindClutch(List<Sample> samples, bool ct, out long start)
        {
            start = 0;
            int enemies = 0, alone = 0;
            foreach (var s in samples)
            {
                int mine = ct ? s.Ct : s.T, rivals = ct ? s.T : s.Ct;
                if (mine < 0) continue;
                if (mine != 1) { if (mine > 1) { alone = 0; enemies = 0; start = 0; } continue; }
                if (alone++ == 0) start = s.Time;
                // Los vivos solo pueden bajar: la primera lectura clara es la que cuenta.
                if (enemies == 0 && rivals > 0) enemies = rivals;
            }
            return alone >= 2 ? enemies : 0;
        }
    }
}
